using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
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
public sealed class MembershipAssignmentConcurrencyTests(PostgresFixture postgres)
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(25);

    [Fact]
    public async Task Assignment_first_commits_then_revoke_clears_assignment_and_revokes_membership()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedAsync(timeout.Token);
        var barrier = new PausingWorkflowBarrier(MembershipWorkflowKind.Assignment);
        await using var provider = CreateProvider(barrier);
        await using var assignmentScope = CreateScope(provider, "phase2a-assignment-first-assignment");
        await using var revokeScope = CreateScope(provider, "phase2a-assignment-first-revoke");
        Assert.NotSame(assignmentScope.ServiceProvider.GetRequiredService<ValidationDbContext>(), revokeScope.ServiceProvider.GetRequiredService<ValidationDbContext>());
        var assignment = assignmentScope.ServiceProvider.GetRequiredService<AssignTaskWorkflow>();
        var revoke = revokeScope.ServiceProvider.GetRequiredService<RevokeMembershipWorkflow>();

        Task assignmentRun = Task.CompletedTask;
        Task revokeRun = Task.CompletedTask;
        try
        {
            assignmentRun = assignment.ExecuteAsync(ids.OrganizationId, ids.TaskId, ids.TargetMembershipId, timeout.Token);
            await barrier.WaitUntilPausedAsync(timeout.Token);

            var sessionIds = provider.GetRequiredService<BackendPidRegistry>();
            var assignmentPid = await sessionIds.WaitForAsync("phase2a-assignment-first-assignment", timeout.Token);
            revokeRun = revoke.ExecuteAsync(ids.OrganizationId, ids.ActorMembershipId, ids.TargetMembershipId, timeout.Token);
            var revokePid = await sessionIds.WaitForAsync("phase2a-assignment-first-revoke", timeout.Token);
            Assert.NotEqual(assignmentPid, revokePid);

            var blockedPid = await WaitForBlockingPidAsync("phase2a-assignment-first-revoke", assignmentPid, timeout.Token);
            Assert.Equal(revokePid, blockedPid);

            barrier.Release();
            await assignmentRun.WaitAsync(timeout.Token);
            await revokeRun.WaitAsync(timeout.Token);
        }
        finally
        {
            barrier.Release();
        }

        await AssertFinalStateAsync(ids, provider.GetRequiredService<BackendPidRegistry>(),
            "phase2a-assignment-first-assignment", "phase2a-assignment-first-revoke", timeout.Token);
    }

    [Fact]
    public async Task Revoke_first_commits_then_assignment_rechecks_membership_and_is_rejected()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedAsync(timeout.Token, assignTaskAtStart: true);
        var barrier = new PausingWorkflowBarrier(MembershipWorkflowKind.Revoke);
        await using var provider = CreateProvider(barrier);
        await using var revokeScope = CreateScope(provider, "phase2a-revoke-first-revoke");
        await using var assignmentScope = CreateScope(provider, "phase2a-revoke-first-assignment");
        Assert.NotSame(revokeScope.ServiceProvider.GetRequiredService<ValidationDbContext>(), assignmentScope.ServiceProvider.GetRequiredService<ValidationDbContext>());
        var revoke = revokeScope.ServiceProvider.GetRequiredService<RevokeMembershipWorkflow>();
        var assignment = assignmentScope.ServiceProvider.GetRequiredService<AssignTaskWorkflow>();

        Task revokeRun = Task.CompletedTask;
        Task assignmentRun = Task.CompletedTask;
        try
        {
            revokeRun = revoke.ExecuteAsync(ids.OrganizationId, ids.ActorMembershipId, ids.TargetMembershipId, timeout.Token);
            await barrier.WaitUntilPausedAsync(timeout.Token);

            var sessionIds = provider.GetRequiredService<BackendPidRegistry>();
            var revokePid = await sessionIds.WaitForAsync("phase2a-revoke-first-revoke", timeout.Token);
            assignmentRun = assignment.ExecuteAsync(ids.OrganizationId, ids.TaskId, ids.TargetMembershipId, timeout.Token);
            var assignmentPid = await sessionIds.WaitForAsync("phase2a-revoke-first-assignment", timeout.Token);
            Assert.NotEqual(revokePid, assignmentPid);

            var blockedPid = await WaitForBlockingPidAsync("phase2a-revoke-first-assignment", revokePid, timeout.Token);
            Assert.Equal(assignmentPid, blockedPid);

            barrier.Release();
            await revokeRun.WaitAsync(timeout.Token);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => assignmentRun.WaitAsync(timeout.Token));
            Assert.Equal("Membership is not active.", error.Message);
        }
        finally
        {
            barrier.Release();
        }

        await AssertFinalStateAsync(ids, provider.GetRequiredService<BackendPidRegistry>(),
            "phase2a-revoke-first-revoke", "phase2a-revoke-first-assignment", timeout.Token);
    }

    private async Task<SeedIds> SeedAsync(CancellationToken cancellationToken, bool assignTaskAtStart = false)
    {
        await postgres.ResetAsync();
        var organizationId = Guid.NewGuid(); var ownerMembershipId = Guid.NewGuid(); var targetMembershipId = Guid.NewGuid();
        var projectId = Guid.NewGuid(); var taskId = Guid.NewGuid();
        await using var db = postgres.CreateContext(pooling: false);
        db.Organizations.Add(new Organization(organizationId, "Concurrency organization"));
        db.Memberships.AddRange(
            new Membership(organizationId, ownerMembershipId, Guid.NewGuid(), "Owner"),
            new Membership(organizationId, targetMembershipId, Guid.NewGuid(), "Member"));
        db.Projects.Add(new WorkProject(organizationId, projectId, "Concurrency project"));
        db.Tasks.Add(new WorkTask(organizationId, projectId, taskId, assignTaskAtStart ? targetMembershipId : null, TaskState.InProgress));
        await db.SaveChangesAsync(cancellationToken);
        return new SeedIds(organizationId, ownerMembershipId, targetMembershipId, taskId);
    }

    private ServiceProvider CreateProvider(PausingWorkflowBarrier barrier)
    {
        var services = new ServiceCollection();
        services.AddSingleton(barrier);
        services.AddSingleton<IMembershipWorkflowTestBarrier>(sp => sp.GetRequiredService<PausingWorkflowBarrier>());
        services.AddSingleton<BackendPidRegistry>();
        services.AddScoped<DatabaseSessionTag>();
        services.AddDbContext<ValidationDbContext>((sp, options) =>
        {
            var tag = sp.GetRequiredService<DatabaseSessionTag>();
            var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { ApplicationName = tag.Name }.ConnectionString;
            options.UseNpgsql(connectionString);
        });
        services.AddScoped<EfMembershipStore>();
        services.AddScoped<IMembershipStore>(sp => sp.GetRequiredService<EfMembershipStore>());
        services.AddScoped<EfTaskAssignmentStore>();
        services.AddScoped<ITaskAssignmentStore>(sp => sp.GetRequiredService<EfTaskAssignmentStore>());
        services.AddScoped<IAuditWriter, EfAuditWriter>();
        services.AddScoped<IOutboxWriter, EfOutboxWriter>();
        services.AddScoped<EfTransactionCoordinator>();
        services.AddScoped<ITransactionCoordinator, SessionReportingTransactionCoordinator>();
        services.AddScoped<IFailureInjector, NoFailureInjector>();
        services.AddScoped<RevokeMembershipWorkflow>();
        services.AddScoped<AssignTaskWorkflow>();
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static AsyncServiceScope CreateScope(ServiceProvider provider, string applicationName)
    {
        var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<DatabaseSessionTag>().Name = applicationName;
        return scope;
    }

    private async Task<int> WaitForBlockingPidAsync(string blockedApplicationName, int expectedBlockerPid, CancellationToken cancellationToken)
    {
        var observerConnectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            ApplicationName = "phase2a-lock-observer",
            Pooling = false
        }.ConnectionString;
        await using var connection = new NpgsqlConnection(observerConnectionString);
        await connection.OpenAsync(cancellationToken);
        while (true)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT activity.pid
                FROM pg_stat_activity AS activity
                WHERE activity.datname = current_database()
                  AND activity.application_name = @blocked_app
                  AND activity.wait_event_type = 'Lock'
                  AND @blocker_pid = ANY(pg_blocking_pids(activity.pid))
                LIMIT 1
                """;
            command.Parameters.AddWithValue("blocked_app", blockedApplicationName);
            command.Parameters.AddWithValue("blocker_pid", expectedBlockerPid);
            var result = await command.ExecuteScalarAsync(cancellationToken);
            if (result is not null and not DBNull) return Convert.ToInt32(result);
            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken); // Poll cadence only; the DB predicate proves blocking.
        }
    }

    private async Task AssertFinalStateAsync(SeedIds ids, BackendPidRegistry pids, string firstSession, string secondSession, CancellationToken cancellationToken)
    {
        var firstPid = await pids.WaitForAsync(firstSession, cancellationToken);
        var secondPid = await pids.WaitForAsync(secondSession, cancellationToken);
        await using var observer = postgres.CreateContext(pooling: false);
        var pid = await observer.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync(cancellationToken);
        Assert.NotEqual(firstPid, pid);
        Assert.NotEqual(secondPid, pid);
        var membership = await observer.Memberships.SingleAsync(x => x.OrganizationId == ids.OrganizationId && x.Id == ids.TargetMembershipId, cancellationToken);
        var task = await observer.Tasks.SingleAsync(x => x.OrganizationId == ids.OrganizationId && x.Id == ids.TaskId, cancellationToken);
        Assert.Equal(MembershipState.Revoked, membership.State);
        Assert.Null(task.AssigneeMembershipId);
    }

    private sealed record SeedIds(Guid OrganizationId, Guid ActorMembershipId, Guid TargetMembershipId, Guid TaskId);

    private sealed class DatabaseSessionTag { public string Name { get; set; } = "unset"; }

    private sealed class BackendPidRegistry
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource<int>> _pids = new();
        public void Record(string name, int pid) => Source(name).TrySetResult(pid);
        public Task<int> WaitForAsync(string name, CancellationToken cancellationToken) => Source(name).Task.WaitAsync(cancellationToken);
        private TaskCompletionSource<int> Source(string name) => _pids.GetOrAdd(name, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    private sealed class PausingWorkflowBarrier(MembershipWorkflowKind pausedWorkflow) : IMembershipWorkflowTestBarrier
    {
        private readonly TaskCompletionSource<bool> _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task WaitUntilPausedAsync(CancellationToken cancellationToken) => _arrived.Task.WaitAsync(cancellationToken);
        public void Release() => _release.TrySetResult(true);
        public async Task AfterMembershipLockedAsync(MembershipWorkflowKind workflow, CancellationToken cancellationToken)
        {
            if (workflow != pausedWorkflow) return;
            _arrived.TrySetResult(true);
            await _release.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class SessionReportingTransactionCoordinator(
        ValidationDbContext db,
        EfTransactionCoordinator inner,
        DatabaseSessionTag tag,
        BackendPidRegistry pids) : ITransactionCoordinator
    {
        public async Task ExecuteAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
            try
            {
                var backendPid = await db.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync(cancellationToken);
                pids.Record(tag.Name, backendPid);
                await inner.ExecuteAsync(work, cancellationToken);
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }
}
