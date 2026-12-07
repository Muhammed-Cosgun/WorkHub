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
public sealed class AuthorizationConcurrencyTests(PostgresFixture postgres)
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(25);

    [Fact]
    public async Task Invitation_first_authorizes_admin_before_owner_demotes_him()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedAsync(timeout.Token);
        var barrier = new Phase2CBarrier(PausePoint.InvitationAuthorized);
        await using var provider = CreateProvider(barrier);
        await using var inviteScope = CreateScope(provider, "phase2c-invite-first");
        await using var roleScope = CreateScope(provider, "phase2c-invite-first-role-change");
        Assert.NotSame(inviteScope.ServiceProvider.GetRequiredService<ValidationDbContext>(), roleScope.ServiceProvider.GetRequiredService<ValidationDbContext>());
        var invitationWorkflow = inviteScope.ServiceProvider.GetRequiredService<CreateInvitationWorkflow>();
        var roleWorkflow = roleScope.ServiceProvider.GetRequiredService<ChangeAdminToMemberWorkflow>();
        Task<Guid> inviteRun = Task.FromResult(Guid.Empty);
        Task roleRun = Task.CompletedTask;

        try
        {
            inviteRun = invitationWorkflow.ExecuteAsync(ids.OrganizationId, ids.AdminMembershipId, "new-member@example.com", RequestedInvitationRole.Member, timeout.Token);
            await barrier.WaitUntilPausedAsync(timeout.Token);
            var pids = provider.GetRequiredService<BackendPidRegistry>();
            var invitePid = await pids.WaitForAsync("phase2c-invite-first", timeout.Token);
            roleRun = roleWorkflow.ExecuteAsync(ids.OrganizationId, ids.OwnerMembershipId, ids.AdminMembershipId, timeout.Token);
            var rolePid = await pids.WaitForAsync("phase2c-invite-first-role-change", timeout.Token);
            Assert.NotEqual(invitePid, rolePid);
            Assert.Equal(rolePid, await WaitForBlockingPidAsync("phase2c-invite-first-role-change", invitePid, timeout.Token));

            barrier.Release();
            _ = await inviteRun.WaitAsync(timeout.Token);
            await roleRun.WaitAsync(timeout.Token);
        }
        finally { barrier.Release(); }

        await using var observer = postgres.CreateContext(pooling: false);
        Assert.Equal("Member", (await observer.Memberships.SingleAsync(x => x.OrganizationId == ids.OrganizationId && x.Id == ids.AdminMembershipId, timeout.Token)).Role);
        Assert.Single(await observer.Invitations.Where(x => x.OrganizationId == ids.OrganizationId && x.InvitedEmail == "new-member@example.com").ToListAsync(timeout.Token));
        Assert.Single(await observer.AuditRecords.Where(x => x.Action == "MembershipRoleChanged").ToListAsync(timeout.Token));
        Assert.Single(await observer.OutboxMessages.Where(x => x.EventType == "MembershipRoleChanged").ToListAsync(timeout.Token));
    }

    [Fact]
    public async Task Role_change_first_commits_then_invitation_rechecks_membership_role_and_is_rejected()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedAsync(timeout.Token);
        var barrier = new Phase2CBarrier(PausePoint.RoleChanged);
        await using var provider = CreateProvider(barrier);
        await using var roleScope = CreateScope(provider, "phase2c-role-first-change");
        await using var inviteScope = CreateScope(provider, "phase2c-role-first-invite");
        Assert.NotSame(roleScope.ServiceProvider.GetRequiredService<ValidationDbContext>(), inviteScope.ServiceProvider.GetRequiredService<ValidationDbContext>());
        var roleWorkflow = roleScope.ServiceProvider.GetRequiredService<ChangeAdminToMemberWorkflow>();
        var invitationWorkflow = inviteScope.ServiceProvider.GetRequiredService<CreateInvitationWorkflow>();
        Task roleRun = Task.CompletedTask;
        Task<Guid> inviteRun = Task.FromResult(Guid.Empty);

        try
        {
            roleRun = roleWorkflow.ExecuteAsync(ids.OrganizationId, ids.OwnerMembershipId, ids.AdminMembershipId, timeout.Token);
            await barrier.WaitUntilPausedAsync(timeout.Token);
            var pids = provider.GetRequiredService<BackendPidRegistry>();
            var rolePid = await pids.WaitForAsync("phase2c-role-first-change", timeout.Token);
            inviteRun = invitationWorkflow.ExecuteAsync(ids.OrganizationId, ids.AdminMembershipId, "denied@example.com", RequestedInvitationRole.Member, timeout.Token);
            var invitePid = await pids.WaitForAsync("phase2c-role-first-invite", timeout.Token);
            Assert.NotEqual(rolePid, invitePid);
            Assert.Equal(invitePid, await WaitForBlockingPidAsync("phase2c-role-first-invite", rolePid, timeout.Token));

            barrier.Release();
            await roleRun.WaitAsync(timeout.Token);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => inviteRun.WaitAsync(timeout.Token));
            Assert.Equal("Actor is not allowed to create this invitation.", error.Message);
        }
        finally { barrier.Release(); }

        await using var observer = postgres.CreateContext(pooling: false);
        Assert.Equal("Member", (await observer.Memberships.SingleAsync(x => x.OrganizationId == ids.OrganizationId && x.Id == ids.AdminMembershipId, timeout.Token)).Role);
        Assert.Empty(await observer.Invitations.Where(x => x.OrganizationId == ids.OrganizationId).ToListAsync(timeout.Token));
    }

    [Fact]
    public async Task Member_cannot_create_invitation()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedAsync(timeout.Token, actorRole: "Member");
        var barrier = new Phase2CBarrier(PausePoint.None);
        await using var provider = CreateProvider(barrier);
        await using var scope = CreateScope(provider, "phase2c-member-denied");
        var workflow = scope.ServiceProvider.GetRequiredService<CreateInvitationWorkflow>();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.ExecuteAsync(ids.OrganizationId, ids.AdminMembershipId,
            "blocked@example.com", RequestedInvitationRole.Member, timeout.Token));
        Assert.Equal("Actor is not allowed to create this invitation.", error.Message);
        await using var observer = postgres.CreateContext(pooling: false);
        Assert.Empty(await observer.Invitations.Where(x => x.OrganizationId == ids.OrganizationId).ToListAsync(timeout.Token));
    }

    [Fact]
    public async Task Admin_can_create_member_invitation()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedAsync(timeout.Token);
        var barrier = new Phase2CBarrier(PausePoint.None);
        await using var provider = CreateProvider(barrier);
        await using var scope = CreateScope(provider, "phase2c-admin-member");
        var workflow = scope.ServiceProvider.GetRequiredService<CreateInvitationWorkflow>();
        var invitationId = await workflow.ExecuteAsync(ids.OrganizationId, ids.AdminMembershipId,
            "allowed@example.com", RequestedInvitationRole.Member, timeout.Token);
        await using var observer = postgres.CreateContext(pooling: false);
        Assert.Equal("Pending", (await observer.Invitations.SingleAsync(x => x.OrganizationId == ids.OrganizationId && x.Id == invitationId, timeout.Token)).State.ToString());
    }

    [Theory]
    [InlineData(RequestedInvitationRole.Admin)]
    [InlineData(RequestedInvitationRole.Owner)]
    public async Task Admin_cannot_invite_admin_or_owner(RequestedInvitationRole role)
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedAsync(timeout.Token);
        var barrier = new Phase2CBarrier(PausePoint.None);
        await using var provider = CreateProvider(barrier);
        await using var scope = CreateScope(provider, "phase2c-admin-denied-role");
        var workflow = scope.ServiceProvider.GetRequiredService<CreateInvitationWorkflow>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.ExecuteAsync(ids.OrganizationId, ids.AdminMembershipId,
            "not-allowed@example.com", role, timeout.Token));
        await using var observer = postgres.CreateContext(pooling: false);
        Assert.Empty(await observer.Invitations.Where(x => x.OrganizationId == ids.OrganizationId).ToListAsync(timeout.Token));
    }

    [Fact]
    public async Task Owner_is_not_limited_by_admin_invitation_role_policy()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        var ids = await SeedAsync(timeout.Token);
        var barrier = new Phase2CBarrier(PausePoint.None);
        await using var provider = CreateProvider(barrier);
        await using var scope = CreateScope(provider, "phase2c-owner-invitations");
        var workflow = scope.ServiceProvider.GetRequiredService<CreateInvitationWorkflow>();
        var adminInvitation = await workflow.ExecuteAsync(ids.OrganizationId, ids.OwnerMembershipId,
            "future-admin@example.com", RequestedInvitationRole.Admin, timeout.Token);
        var ownerInvitation = await workflow.ExecuteAsync(ids.OrganizationId, ids.OwnerMembershipId,
            "future-owner@example.com", RequestedInvitationRole.Owner, timeout.Token);
        await using var observer = postgres.CreateContext(pooling: false);
        Assert.Equal(2, await observer.Invitations.CountAsync(x => x.OrganizationId == ids.OrganizationId, timeout.Token));
        Assert.Contains(adminInvitation, await observer.Invitations.Select(x => x.Id).ToListAsync(timeout.Token));
        Assert.Contains(ownerInvitation, await observer.Invitations.Select(x => x.Id).ToListAsync(timeout.Token));
    }

    [Fact]
    public async Task Membership_from_another_organization_cannot_authorize_invitation()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        await postgres.ResetAsync();
        var firstOrg = Guid.NewGuid(); var secondOrg = Guid.NewGuid();
        var firstOwner = Guid.NewGuid(); var foreignAdmin = Guid.NewGuid(); var secondOwner = Guid.NewGuid();
        await using (var seed = postgres.CreateContext(pooling: false))
        {
            seed.Organizations.AddRange(new Organization(firstOrg, "Org A"), new Organization(secondOrg, "Org B"));
            seed.Memberships.AddRange(
                new Membership(firstOrg, firstOwner, Guid.NewGuid(), "Owner"),
                new Membership(firstOrg, foreignAdmin, Guid.NewGuid(), "Admin"),
                new Membership(secondOrg, secondOwner, Guid.NewGuid(), "Owner"));
            await seed.SaveChangesAsync(timeout.Token);
        }

        var barrier = new Phase2CBarrier(PausePoint.None);
        await using var provider = CreateProvider(barrier);
        await using var scope = CreateScope(provider, "phase2c-foreign-membership");
        var workflow = scope.ServiceProvider.GetRequiredService<CreateInvitationWorkflow>();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.ExecuteAsync(secondOrg, foreignAdmin,
            "foreign@example.com", RequestedInvitationRole.Member, timeout.Token));
        Assert.Equal("Actor is not a member of this organization.", error.Message);
        await using var observer = postgres.CreateContext(pooling: false);
        Assert.Empty(await observer.Invitations.Where(x => x.OrganizationId == secondOrg).ToListAsync(timeout.Token));
    }

    private async Task<SeedIds> SeedAsync(CancellationToken cancellationToken, string actorRole = "Admin")
    {
        await postgres.ResetAsync();
        var orgId = Guid.NewGuid(); var ownerId = Guid.NewGuid(); var actorId = Guid.NewGuid();
        await using var db = postgres.CreateContext(pooling: false);
        db.Organizations.Add(new Organization(orgId, "Authorization concurrency"));
        db.Memberships.AddRange(
            new Membership(orgId, ownerId, Guid.NewGuid(), "Owner"),
            new Membership(orgId, actorId, Guid.NewGuid(), actorRole));
        await db.SaveChangesAsync(cancellationToken);
        return new SeedIds(orgId, ownerId, actorId);
    }

    private ServiceProvider CreateProvider(Phase2CBarrier barrier)
    {
        var services = new ServiceCollection();
        services.AddSingleton(barrier);
        services.AddSingleton<IMembershipWorkflowTestBarrier>(sp => sp.GetRequiredService<Phase2CBarrier>());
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
        services.AddScoped<EfTransactionCoordinator>();
        services.AddScoped<ITransactionCoordinator, SessionReportingTransactionCoordinator>();
        services.AddScoped<CreateInvitationWorkflow>();
        services.AddScoped<ChangeAdminToMemberWorkflow>();
        services.AddScoped<IAuditWriter, EfAuditWriter>();
        services.AddScoped<IOutboxWriter, EfOutboxWriter>();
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
        { ApplicationName = "phase2c-lock-observer", Pooling = false }.ConnectionString;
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
            await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken); // Poll cadence only; lock proof comes from PostgreSQL.
        }
    }

    private sealed record SeedIds(Guid OrganizationId, Guid OwnerMembershipId, Guid AdminMembershipId);
    private sealed class DatabaseSessionTag { public string Name { get; set; } = "unset"; }
    private sealed class BackendPidRegistry
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource<int>> _pids = new();
        public void Record(string name, int pid) => Source(name).TrySetResult(pid);
        public Task<int> WaitForAsync(string name, CancellationToken cancellationToken) => Source(name).Task.WaitAsync(cancellationToken);
        private TaskCompletionSource<int> Source(string name) => _pids.GetOrAdd(name, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    private enum PausePoint { None, InvitationAuthorized, RoleChanged }
    private sealed class Phase2CBarrier(PausePoint pausePoint) : IMembershipWorkflowTestBarrier
    {
        private readonly TaskCompletionSource<bool> _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _claimed;
        public Task WaitUntilPausedAsync(CancellationToken cancellationToken) => _arrived.Task.WaitAsync(cancellationToken);
        public void Release() => _release.TrySetResult(true);
        public Task AfterMembershipLockedAsync(MembershipWorkflowKind workflow, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AfterOrganizationLockedAsync(MembershipWorkflowKind workflow, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AfterInvitationMembershipReadyAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AfterInvitationAuthorizedAsync(CancellationToken cancellationToken) => pausePoint == PausePoint.InvitationAuthorized ? PauseOnceAsync(cancellationToken) : Task.CompletedTask;
        public Task AfterMembershipRoleChangedAsync(CancellationToken cancellationToken) => pausePoint == PausePoint.RoleChanged ? PauseOnceAsync(cancellationToken) : Task.CompletedTask;
        private async Task PauseOnceAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _claimed, 1) != 0) return;
            _arrived.TrySetResult(true);
            await _release.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class SessionReportingTransactionCoordinator(
        ValidationDbContext db, EfTransactionCoordinator inner, DatabaseSessionTag tag, BackendPidRegistry pids) : ITransactionCoordinator
    {
        public async Task ExecuteAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
            try
            {
                var pid = await db.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync(cancellationToken);
                pids.Record(tag.Name, pid);
                await inner.ExecuteAsync(work, cancellationToken);
            }
            finally { await db.Database.CloseConnectionAsync(); }
        }
    }
}
