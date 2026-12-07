using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Validation.Domain;
using Validation.Modules.Audit;
using Validation.Modules.Organization;
using Validation.Modules.Outbox;
using Validation.Modules.WorkManagement;
using Validation.Orchestration;
using Validation.Persistence;
using Xunit;

namespace Validation.Postgres.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class RevokeMembershipTests(PostgresFixture postgres)
{
    [Fact]
    public void DbContext_registration_is_scoped_to_one_instance()
    {
        var services = new ServiceCollection().AddValidationPersistence("Host=localhost;Database=unused;Username=unused;Password=unused");
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var first = scope.ServiceProvider.GetRequiredService<ValidationDbContext>();
        var second = scope.ServiceProvider.GetRequiredService<ValidationDbContext>();
        Assert.Same(first, second);
    }

    [Fact]
    public async Task Successful_workflow_commits_all_module_changes_visible_to_independent_context()
    {
        var ids = await SeedAsync();
        await using (var db = postgres.CreateContext())
            await BuildWorkflow(db, new NoFailureInjector()).ExecuteAsync(ids.Org, ids.ActorMembership, ids.TargetMembership);

        await using var observer = postgres.CreateContext();
        var member = await observer.Memberships.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.TargetMembership);
        var openTask = await observer.Tasks.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.OpenTask);
        var doneTask = await observer.Tasks.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.DoneTask);
        Assert.Equal(MembershipState.Revoked, member.State);
        Assert.Null(openTask.AssigneeMembershipId);
        Assert.Equal(ids.TargetMembership, doneTask.AssigneeMembershipId);
        Assert.Single(await observer.AuditRecords.ToListAsync());
        Assert.Single(await observer.OutboxMessages.ToListAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostgreSql_row_lock_blocks_another_transaction_until_release(bool includeOrganizationLock)
    {
        var ids = await SeedAsync();
        await using var first = postgres.CreateContext();
        await using var firstTransaction = await first.Database.BeginTransactionAsync();
        var firstStore = new EfMembershipStore(first);
        if (includeOrganizationLock) await firstStore.LockOrganizationAsync(ids.Org, CancellationToken.None);
        await firstStore.LockMembershipAsync(ids.Org, ids.TargetMembership, CancellationToken.None);

        var secondStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondAttempt = Task.Run(async () =>
        {
            await using var second = postgres.CreateContext();
            await using var secondTransaction = await second.Database.BeginTransactionAsync();
            secondStarted.SetResult(true);
            var secondStore = new EfMembershipStore(second);
            if (includeOrganizationLock) await secondStore.LockOrganizationAsync(ids.Org, CancellationToken.None);
            await secondStore.LockMembershipAsync(ids.Org, ids.TargetMembership, CancellationToken.None);
            await secondTransaction.CommitAsync();
        });

        await secondStarted.Task;
        await Task.Delay(TimeSpan.FromMilliseconds(300));
        Assert.False(secondAttempt.IsCompleted, "Second transaction should be waiting for a held row lock.");
        await firstTransaction.CommitAsync();
        await secondAttempt.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(RevokeStage.TaskAssignmentsCleared)]
    [InlineData(RevokeStage.MembershipRevoked)]
    [InlineData(RevokeStage.AuditWritten)]
    public async Task Injected_failure_rolls_back_every_write_visible_to_independent_context(RevokeStage stage)
    {
        var ids = await SeedAsync();
        await using (var db = postgres.CreateContext())
        {
            var workflow = BuildWorkflow(db, new ThrowAtStage(stage));
            await Assert.ThrowsAsync<InjectedFailure>(() => workflow.ExecuteAsync(ids.Org, ids.ActorMembership, ids.TargetMembership));
        }

        await using var observer = postgres.CreateContext();
        var member = await observer.Memberships.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.TargetMembership);
        var openTask = await observer.Tasks.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.OpenTask);
        Assert.Equal(MembershipState.Active, member.State);
        Assert.Equal(ids.TargetMembership, openTask.AssigneeMembershipId);
        Assert.Empty(await observer.AuditRecords.ToListAsync());
        Assert.Empty(await observer.OutboxMessages.ToListAsync());
    }

    private RevokeMembershipWorkflow BuildWorkflow(ValidationDbContext db, IFailureInjector injector) => new(
        new EfTransactionCoordinator(db), new EfMembershipStore(db), new EfTaskAssignmentStore(db),
        new EfAuditWriter(db), new EfOutboxWriter(db), injector, new NoMembershipWorkflowTestBarrier());

    private async Task<SeedIds> SeedAsync()
    {
        await postgres.ResetAsync();
        var org = Guid.NewGuid(); var actor = Guid.NewGuid(); var target = Guid.NewGuid(); var project = Guid.NewGuid();
        var openTask = Guid.NewGuid(); var doneTask = Guid.NewGuid();
        await using var db = postgres.CreateContext();
        db.Organizations.Add(new Organization(org, "Spike organization"));
        db.Memberships.AddRange(new Membership(org, actor, Guid.NewGuid(), "Admin"), new Membership(org, target, Guid.NewGuid()));
        db.Projects.Add(new WorkProject(org, project, "Spike project"));
        db.Tasks.AddRange(new WorkTask(org, project, openTask, target, TaskState.InProgress), new WorkTask(org, project, doneTask, target, TaskState.Done));
        await db.SaveChangesAsync();
        return new SeedIds(org, actor, target, openTask, doneTask);
    }

    private sealed record SeedIds(Guid Org, Guid ActorMembership, Guid TargetMembership, Guid OpenTask, Guid DoneTask);
    private sealed class InjectedFailure : Exception { }
    private sealed class ThrowAtStage(RevokeStage target) : IFailureInjector
    {
        public void At(RevokeStage stage) { if (stage == target) throw new InjectedFailure(); }
    }
}
