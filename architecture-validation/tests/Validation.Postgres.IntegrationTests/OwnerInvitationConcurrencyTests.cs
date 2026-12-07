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
public sealed class OwnerInvitationConcurrencyTests(PostgresFixture postgres)
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(25);

    [Fact]
    public async Task Concurrent_owner_transfers_serialize_and_recheck_current_owner_role()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedOwnerScenarioAsync(timeout.Token);
        var barrier = new Phase2BBarrier(PausePoint.OwnerAfterOrganizationLock);
        await using var provider = CreateProvider(barrier);
        await using var firstScope = CreateScope(provider, "phase2b-owner-first");
        await using var secondScope = CreateScope(provider, "phase2b-owner-second");
        var firstContext = firstScope.ServiceProvider.GetRequiredService<ValidationDbContext>();
        var secondContext = secondScope.ServiceProvider.GetRequiredService<ValidationDbContext>();
        Assert.NotSame(firstContext, secondContext);
        var first = firstScope.ServiceProvider.GetRequiredService<OwnerTransferWorkflow>();
        var second = secondScope.ServiceProvider.GetRequiredService<OwnerTransferWorkflow>();

        Task firstRun = Task.CompletedTask;
        Task secondRun = Task.CompletedTask;
        try
        {
            firstRun = first.ExecuteAsync(ids.OrganizationId, ids.OwnerMembershipId, ids.FirstTargetMembershipId, timeout.Token);
            await barrier.WaitUntilPausedAsync(timeout.Token);
            var pids = provider.GetRequiredService<BackendPidRegistry>();
            var firstPid = await pids.WaitForAsync("phase2b-owner-first", timeout.Token);

            secondRun = second.ExecuteAsync(ids.OrganizationId, ids.OwnerMembershipId, ids.SecondTargetMembershipId, timeout.Token);
            var secondPid = await pids.WaitForAsync("phase2b-owner-second", timeout.Token);
            Assert.NotEqual(firstPid, secondPid);
            var blockedPid = await WaitForBlockingPidAsync("phase2b-owner-second", firstPid, timeout.Token);
            Assert.Equal(secondPid, blockedPid);

            barrier.Release();
            await firstRun.WaitAsync(timeout.Token);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => secondRun.WaitAsync(timeout.Token));
            Assert.Equal("Only the current Owner can transfer ownership.", error.Message);
        }
        finally
        {
            barrier.Release();
        }

        await AssertOwnerFinalStateAsync(ids, provider.GetRequiredService<BackendPidRegistry>(), timeout.Token);
    }

    [Fact]
    public async Task Duplicate_invitation_acceptance_is_serialized_idempotent_and_emits_one_outbox_event()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedInvitationScenarioAsync(timeout.Token);
        var barrier = new Phase2BBarrier(PausePoint.InvitationAfterMembershipCreated);
        await using var provider = CreateProvider(barrier);
        await using var firstScope = CreateScope(provider, "phase2b-invite-first");
        await using var secondScope = CreateScope(provider, "phase2b-invite-second");
        Assert.NotSame(firstScope.ServiceProvider.GetRequiredService<ValidationDbContext>(), secondScope.ServiceProvider.GetRequiredService<ValidationDbContext>());
        var first = firstScope.ServiceProvider.GetRequiredService<AcceptInvitationWorkflow>();
        var second = secondScope.ServiceProvider.GetRequiredService<AcceptInvitationWorkflow>();

        Task<InvitationAcceptanceResult> firstRun = Task.FromResult(new InvitationAcceptanceResult(Guid.Empty, false));
        Task<InvitationAcceptanceResult> secondRun = Task.FromResult(new InvitationAcceptanceResult(Guid.Empty, false));
        try
        {
            firstRun = first.ExecuteAsync(ids.OrganizationId, ids.InvitationId, ids.UserId, "MEMBER@example.com", timeout.Token);
            await barrier.WaitUntilPausedAsync(timeout.Token);
            var pids = provider.GetRequiredService<BackendPidRegistry>();
            var firstPid = await pids.WaitForAsync("phase2b-invite-first", timeout.Token);

            secondRun = second.ExecuteAsync(ids.OrganizationId, ids.InvitationId, ids.UserId, "member@example.com", timeout.Token);
            var secondPid = await pids.WaitForAsync("phase2b-invite-second", timeout.Token);
            Assert.NotEqual(firstPid, secondPid);
            var blockedPid = await WaitForBlockingPidAsync("phase2b-invite-second", firstPid, timeout.Token);
            Assert.Equal(secondPid, blockedPid);

            barrier.Release();
            var firstResult = await firstRun.WaitAsync(timeout.Token);
            var secondResult = await secondRun.WaitAsync(timeout.Token);
            Assert.False(firstResult.AlreadyAccepted);
            Assert.True(secondResult.AlreadyAccepted);
            Assert.Equal(firstResult.MembershipId, secondResult.MembershipId);

            // A different user cannot take over an already accepted Invitation, even with the same address.
            await using var differentUserScope = CreateScope(provider, "phase2b-invite-different-user");
            var differentUser = differentUserScope.ServiceProvider.GetRequiredService<AcceptInvitationWorkflow>();
            var differentUserError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                differentUser.ExecuteAsync(ids.OrganizationId, ids.InvitationId, Guid.NewGuid(), "member@example.com", timeout.Token));
            Assert.Equal("Invitation has already been accepted by another user.", differentUserError.Message);
        }
        finally
        {
            barrier.Release();
        }

        await AssertInvitationFinalStateAsync(ids, provider.GetRequiredService<BackendPidRegistry>(), timeout.Token);
    }

    [Fact]
    public async Task Invitation_with_nonmatching_verified_email_is_rejected_without_membership_or_outbox()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedInvitationScenarioAsync(timeout.Token);
        var barrier = new Phase2BBarrier(PausePoint.None);
        await using var provider = CreateProvider(barrier);
        await using var scope = CreateScope(provider, "phase2b-invite-wrong-email");
        var accept = scope.ServiceProvider.GetRequiredService<AcceptInvitationWorkflow>();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            accept.ExecuteAsync(ids.OrganizationId, ids.InvitationId, ids.UserId, "attacker@example.net", timeout.Token));
        Assert.Equal("Verified email does not match the invitation.", error.Message);

        await using var observer = postgres.CreateContext(pooling: false);
        Assert.Equal("Pending", (await observer.Invitations.SingleAsync(x => x.OrganizationId == ids.OrganizationId && x.Id == ids.InvitationId, timeout.Token)).State.ToString());
        Assert.Empty(await observer.Memberships.Where(x => x.OrganizationId == ids.OrganizationId && x.UserId == ids.UserId).ToListAsync(timeout.Token));
        Assert.Empty(await observer.OutboxMessages.ToListAsync(timeout.Token));
    }

    private async Task<OwnerSeed> SeedOwnerScenarioAsync(CancellationToken cancellationToken)
    {
        await postgres.ResetAsync();
        var orgId = Guid.NewGuid(); var ownerId = Guid.NewGuid(); var firstTargetId = Guid.NewGuid(); var secondTargetId = Guid.NewGuid();
        await using var db = postgres.CreateContext(pooling: false);
        db.Organizations.Add(new Organization(orgId, "Owner concurrency"));
        db.Memberships.AddRange(
            new Membership(orgId, ownerId, Guid.NewGuid(), "Owner"),
            new Membership(orgId, firstTargetId, Guid.NewGuid(), "Member"),
            new Membership(orgId, secondTargetId, Guid.NewGuid(), "Member"));
        await db.SaveChangesAsync(cancellationToken);
        return new OwnerSeed(orgId, ownerId, firstTargetId, secondTargetId);
    }

    private async Task<InvitationSeed> SeedInvitationScenarioAsync(CancellationToken cancellationToken)
    {
        await postgres.ResetAsync();
        var orgId = Guid.NewGuid(); var ownerId = Guid.NewGuid(); var invitationId = Guid.NewGuid(); var userId = Guid.NewGuid();
        await using var db = postgres.CreateContext(pooling: false);
        db.Organizations.Add(new Organization(orgId, "Invitation concurrency"));
        db.Memberships.Add(new Membership(orgId, ownerId, Guid.NewGuid(), "Owner"));
        db.Invitations.Add(new Invitation(orgId, invitationId, "member@example.com"));
        await db.SaveChangesAsync(cancellationToken);
        return new InvitationSeed(orgId, invitationId, userId);
    }

    private ServiceProvider CreateProvider(Phase2BBarrier barrier)
    {
        var services = new ServiceCollection();
        services.AddSingleton(barrier);
        services.AddSingleton<IMembershipWorkflowTestBarrier>(sp => sp.GetRequiredService<Phase2BBarrier>());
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
        services.AddScoped<IInvitationStore, EfInvitationStore>();
        services.AddScoped<EfTaskAssignmentStore>();
        services.AddScoped<ITaskAssignmentStore>(sp => sp.GetRequiredService<EfTaskAssignmentStore>());
        services.AddScoped<IAuditWriter, EfAuditWriter>();
        services.AddScoped<IOutboxWriter, EfOutboxWriter>();
        services.AddScoped<EfTransactionCoordinator>();
        services.AddScoped<ITransactionCoordinator, SessionReportingTransactionCoordinator>();
        services.AddScoped<IFailureInjector, NoFailureInjector>();
        services.AddScoped<OwnerTransferWorkflow>();
        services.AddScoped<AcceptInvitationWorkflow>();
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
        var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        { ApplicationName = "phase2b-lock-observer", Pooling = false }.ConnectionString;
        await using var connection = new NpgsqlConnection(connectionString);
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
            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken); // Polling cadence only; PostgreSQL supplies the blocking proof.
        }
    }

    private async Task AssertOwnerFinalStateAsync(OwnerSeed ids, BackendPidRegistry pids, CancellationToken cancellationToken)
    {
        var firstPid = await pids.WaitForAsync("phase2b-owner-first", cancellationToken);
        var secondPid = await pids.WaitForAsync("phase2b-owner-second", cancellationToken);
        await using var observer = postgres.CreateContext(pooling: false);
        var observerPid = await observer.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync(cancellationToken);
        Assert.NotEqual(firstPid, observerPid); Assert.NotEqual(secondPid, observerPid);
        var members = await observer.Memberships.Where(x => x.OrganizationId == ids.OrganizationId).ToListAsync(cancellationToken);
        Assert.Single(members, x => x.State == MembershipState.Active && x.Role == "Owner");
        Assert.Equal("Admin", members.Single(x => x.Id == ids.OwnerMembershipId).Role);
        Assert.Equal("Owner", members.Single(x => x.Id == ids.FirstTargetMembershipId).Role);
        Assert.Equal("Member", members.Single(x => x.Id == ids.SecondTargetMembershipId).Role);
        Assert.Single(await observer.AuditRecords.Where(x => x.Action == "OwnerTransferred").ToListAsync(cancellationToken));
        Assert.Single(await observer.OutboxMessages.Where(x => x.EventType == "OwnerTransferred").ToListAsync(cancellationToken));
    }

    private async Task AssertInvitationFinalStateAsync(InvitationSeed ids, BackendPidRegistry pids, CancellationToken cancellationToken)
    {
        var firstPid = await pids.WaitForAsync("phase2b-invite-first", cancellationToken);
        var secondPid = await pids.WaitForAsync("phase2b-invite-second", cancellationToken);
        await using var observer = postgres.CreateContext(pooling: false);
        var observerPid = await observer.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync(cancellationToken);
        Assert.NotEqual(firstPid, observerPid); Assert.NotEqual(secondPid, observerPid);
        var invite = await observer.Invitations.SingleAsync(x => x.OrganizationId == ids.OrganizationId && x.Id == ids.InvitationId, cancellationToken);
        Assert.Equal(InvitationState.Accepted, invite.State);
        Assert.Equal(ids.UserId, invite.AcceptedByUserId);
        var members = await observer.Memberships.Where(x => x.OrganizationId == ids.OrganizationId && x.UserId == ids.UserId).ToListAsync(cancellationToken);
        Assert.Single(members);
        Assert.Equal(MembershipState.Active, members[0].State);
        Assert.Equal("Member", members[0].Role);
        Assert.Single(await observer.OutboxMessages.Where(x => x.EventType == "InvitationAccepted").ToListAsync(cancellationToken));
    }

    private sealed record OwnerSeed(Guid OrganizationId, Guid OwnerMembershipId, Guid FirstTargetMembershipId, Guid SecondTargetMembershipId);
    private sealed record InvitationSeed(Guid OrganizationId, Guid InvitationId, Guid UserId);
    private sealed class DatabaseSessionTag { public string Name { get; set; } = "unset"; }

    private sealed class BackendPidRegistry
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource<int>> _pids = new();
        public void Record(string name, int pid) => Source(name).TrySetResult(pid);
        public Task<int> WaitForAsync(string name, CancellationToken cancellationToken) => Source(name).Task.WaitAsync(cancellationToken);
        private TaskCompletionSource<int> Source(string name) => _pids.GetOrAdd(name, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    private enum PausePoint { None, OwnerAfterOrganizationLock, InvitationAfterMembershipCreated }

    private sealed class Phase2BBarrier(PausePoint pausePoint) : IMembershipWorkflowTestBarrier
    {
        private readonly TaskCompletionSource<bool> _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _claimed;
        public Task WaitUntilPausedAsync(CancellationToken cancellationToken) => _arrived.Task.WaitAsync(cancellationToken);
        public void Release() => _release.TrySetResult(true);
        public Task AfterMembershipLockedAsync(MembershipWorkflowKind workflow, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AfterOrganizationLockedAsync(MembershipWorkflowKind workflow, CancellationToken cancellationToken) =>
            pausePoint == PausePoint.OwnerAfterOrganizationLock && workflow == MembershipWorkflowKind.OwnerTransfer
                ? PauseOnceAsync(cancellationToken) : Task.CompletedTask;
        public Task AfterInvitationMembershipReadyAsync(CancellationToken cancellationToken) =>
            pausePoint == PausePoint.InvitationAfterMembershipCreated ? PauseOnceAsync(cancellationToken) : Task.CompletedTask;
        private async Task PauseOnceAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _claimed, 1) != 0) return;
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
