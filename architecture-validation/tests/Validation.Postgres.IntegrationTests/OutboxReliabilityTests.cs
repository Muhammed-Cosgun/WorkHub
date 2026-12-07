using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Validation.Domain;
using Validation.Modules.Audit;
using Validation.Modules.Outbox;
using Validation.Modules.Organization;
using Validation.Modules.WorkManagement;
using Validation.Orchestration;
using Validation.Persistence;
using Xunit;

namespace Validation.Postgres.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class OutboxReliabilityTests(PostgresFixture postgres)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(25);
    private static readonly OutboxDispatchOptions Options = new(1, TimeSpan.FromSeconds(30), 3, TimeSpan.FromSeconds(10));

    [Fact]
    public async Task Outbox_and_business_audit_writes_are_invisible_to_worker_until_transaction_commit()
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var ids = await SeedBusinessAsync(timeout.Token);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var business = postgres.CreateContext();
        var transaction = new EfTransactionCoordinator(business);
        var work = transaction.ExecuteAsync(async ct =>
        {
            var task = await business.Tasks.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Task, ct);
            task.ClearAssignee();
            (await business.Memberships.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Member, ct)).Revoke();
            await business.SaveChangesAsync(ct);
            await new EfAuditWriter(business).WriteMembershipRevokedAsync(ids.Org, ids.Owner, ids.Member, ct);
            await new EfOutboxWriter(business).AppendMembershipRevokedAsync(ids.Org, ids.Member, ct);
            ready.SetResult();
            await release.Task.WaitAsync(ct);
        }, timeout.Token);

        try
        {
            await ready.Task.WaitAsync(timeout.Token);
            await using var observer = postgres.CreateContext(pooling: false);
            Assert.Equal(MembershipState.Active, (await observer.Memberships.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Member, timeout.Token)).State);
            Assert.Equal(ids.Member, (await observer.Tasks.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Task, timeout.Token)).AssigneeMembershipId);
            Assert.Empty(await observer.OutboxMessages.ToListAsync(timeout.Token));
            Assert.Empty(await observer.AuditRecords.ToListAsync(timeout.Token));
            Assert.Empty(await new EfOutboxStore(observer).ClaimDueAsync(10, DateTimeOffset.UtcNow.AddMinutes(1), TimeSpan.FromMinutes(1), 3, timeout.Token));

            release.SetResult();
            await work.WaitAsync(timeout.Token);
            await using var committed = postgres.CreateContext(pooling: false);
            Assert.Equal(MembershipState.Revoked, (await committed.Memberships.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Member, timeout.Token)).State);
            Assert.Null((await committed.Tasks.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Task, timeout.Token)).AssigneeMembershipId);
            Assert.Single(await committed.AuditRecords.ToListAsync(timeout.Token));
            Assert.Single(await committed.OutboxMessages.ToListAsync(timeout.Token));
            Assert.Single(await new EfOutboxStore(committed).ClaimDueAsync(10, DateTimeOffset.UtcNow.AddMinutes(1), TimeSpan.FromMinutes(1), 3, timeout.Token));
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task Transaction_rollback_removes_business_audit_and_outbox_writes()
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var ids = await SeedBusinessAsync(timeout.Token);
        await using (var db = postgres.CreateContext())
        {
            var workflow = new EfTransactionCoordinator(db);
            await Assert.ThrowsAsync<ForcedRollback>(() => workflow.ExecuteAsync(async ct =>
            {
                (await db.Memberships.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Member, ct)).Revoke();
                (await db.Tasks.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Task, ct)).ClearAssignee();
                await db.SaveChangesAsync(ct);
                await new EfAuditWriter(db).WriteMembershipRevokedAsync(ids.Org, ids.Owner, ids.Member, ct);
                await new EfOutboxWriter(db).AppendMembershipRevokedAsync(ids.Org, ids.Member, ct);
                throw new ForcedRollback();
            }, timeout.Token));
        }

        await using var independent = postgres.CreateContext(pooling: false);
        Assert.Equal(MembershipState.Active, (await independent.Memberships.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Member, timeout.Token)).State);
        Assert.Equal(ids.Member, (await independent.Tasks.SingleAsync(x => x.OrganizationId == ids.Org && x.Id == ids.Task, timeout.Token)).AssigneeMembershipId);
        Assert.Empty(await independent.AuditRecords.ToListAsync(timeout.Token));
        Assert.Empty(await independent.OutboxMessages.ToListAsync(timeout.Token));
        Assert.Empty(await new EfOutboxStore(independent).ClaimDueAsync(10, DateTimeOffset.UtcNow.AddMinutes(1), TimeSpan.FromMinutes(1), 3, timeout.Token));
    }

    [Fact]
    public async Task Two_workers_claim_distinct_messages_in_parallel_without_holding_publish_transaction()
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var seed = await SeedMessagesAsync(2, DateTimeOffset.UtcNow, timeout.Token);
        var publisher = new GatedPublisher();
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var provider = CreateWorkerProvider(publisher, clock, new NoOutboxCrashHook());
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();
        var firstDb = first.ServiceProvider.GetRequiredService<ValidationDbContext>();
        var secondDb = second.ServiceProvider.GetRequiredService<ValidationDbContext>();
        await firstDb.Database.OpenConnectionAsync(timeout.Token);
        await secondDb.Database.OpenConnectionAsync(timeout.Token);
        var firstPid = await BackendPidAsync(firstDb, timeout.Token);
        var secondPid = await BackendPidAsync(secondDb, timeout.Token);
        Assert.NotEqual(firstPid, secondPid);
        var workerA = first.ServiceProvider.GetRequiredService<OutboxDispatcher>();
        var workerB = second.ServiceProvider.GetRequiredService<OutboxDispatcher>();

        var firstRun = workerA.DispatchOnceAsync(timeout.Token);
        try
        {
            await publisher.WaitForFirstPublishAsync(timeout.Token);
            var secondRun = workerB.DispatchOnceAsync(timeout.Token);
            await publisher.WaitForTwoPublishesAsync(timeout.Token);
            Assert.Equal(2, publisher.EventIds.Count);
            Assert.Equal(2, publisher.EventIds.Distinct().Count());
            Assert.All(publisher.EventIds, id => Assert.Contains(id, seed.EventIds));
            Assert.True(await TransactionIsClosedAsync(firstPid, timeout.Token));
            Assert.True(await TransactionIsClosedAsync(secondPid, timeout.Token));

            // A third worker sees no active claim as eligible while both first claims are in publish.
            await using var thirdDb = postgres.CreateContext(pooling: false);
            Assert.Empty(await new EfOutboxStore(thirdDb).ClaimDueAsync(10, clock.GetUtcNow(), Options.Lease, Options.MaximumAttempts, timeout.Token));
            publisher.Release();
            await Task.WhenAll(firstRun, secondRun).WaitAsync(timeout.Token);
        }
        finally { publisher.Release(); }

        await using var verify = postgres.CreateContext(pooling: false);
        Assert.Equal(2, await verify.OutboxMessages.CountAsync(x => x.Status == OutboxStatus.Completed, timeout.Token));
    }

    [Fact]
    public async Task Concurrent_duplicate_delivery_has_one_logical_consumer_effect()
    {
        using var timeout = new CancellationTokenSource(Timeout);
        await postgres.ResetAsync();
        var eventId = Guid.NewGuid();
        var message = new OutboxClaim(eventId, Guid.NewGuid(), Guid.NewGuid(), "ConcurrentDuplicate", Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddMinutes(1));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;
        var bothReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var first = postgres.CreateContext(pooling: false);
        await using var second = postgres.CreateContext(pooling: false);
        await first.Database.OpenConnectionAsync(timeout.Token);
        await second.Database.OpenConnectionAsync(timeout.Token);
        Assert.NotEqual(await BackendPidAsync(first, timeout.Token), await BackendPidAsync(second, timeout.Token));
        async Task<bool> ConsumeAsync(ValidationDbContext db)
        {
            if (Interlocked.Increment(ref readyCount) == 2) bothReady.SetResult();
            await gate.Task.WaitAsync(timeout.Token);
            return await new EfIdempotentOutboxConsumer(db).HandleAsync(message, timeout.Token);
        }
        var a = ConsumeAsync(first);
        var b = ConsumeAsync(second);
        await bothReady.Task.WaitAsync(timeout.Token);
        gate.SetResult();
        var results = await Task.WhenAll(a, b).WaitAsync(timeout.Token);
        Assert.Single(results, result => result);
        Assert.Single(results, result => !result);
        Assert.Equal(1, await first.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS \"Value\" FROM \"ProcessedOutboxEvents\"").SingleAsync(timeout.Token));
        Assert.Equal(1, await first.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS \"Value\" FROM \"ConsumerEffects\"").SingleAsync(timeout.Token));
    }

    [Fact]
    public async Task Worker_crash_after_claim_is_recovered_after_lease_and_old_claim_token_is_fenced()
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var now = DateTimeOffset.UtcNow;
        var seed = await SeedMessagesAsync(1, now, timeout.Token);
        var clock = new ManualTimeProvider(now);
        var publisher = new RecordingPublisher();
        Guid firstToken;
        await using (var abandoned = postgres.CreateContext())
        {
            await Assert.ThrowsAsync<SimulatedWorkerCrash>(() => Dispatcher(abandoned, publisher, clock,
                new ThrowAtOutboxCrash(OutboxCrashPoint.AfterClaim)).DispatchOnceAsync(timeout.Token));
            var firstRow = await abandoned.OutboxMessages.AsNoTracking().SingleAsync(x => x.Id == seed.EventIds[0], timeout.Token);
            Assert.Equal(OutboxStatus.Processing, firstRow.Status);
            Assert.Equal(1, firstRow.AttemptCount);
            firstToken = firstRow.ClaimToken!.Value;
        }
        Assert.Equal(0, publisher.Attempts);

        clock.Advance(Options.Lease + TimeSpan.FromSeconds(1));
        await using (var recovered = postgres.CreateContext())
        {
            await Assert.ThrowsAsync<SimulatedWorkerCrash>(() => Dispatcher(recovered, publisher, clock,
                new ThrowAtOutboxCrash(OutboxCrashPoint.AfterClaim)).DispatchOnceAsync(timeout.Token));
            var nextRow = await recovered.OutboxMessages.AsNoTracking().SingleAsync(x => x.Id == seed.EventIds[0], timeout.Token);
            Assert.Equal(2, nextRow.AttemptCount);
            Assert.NotEqual(firstToken, nextRow.ClaimToken);
            var store = new EfOutboxStore(recovered);
            Assert.False(await store.CompleteAsync(seed.EventIds[0], firstToken, timeout.Token));
            Assert.True(await store.CompleteAsync(seed.EventIds[0], nextRow.ClaimToken!.Value, timeout.Token));
        }
        await using var verify = postgres.CreateContext(pooling: false);
        Assert.Equal(OutboxStatus.Completed, (await verify.OutboxMessages.SingleAsync(x => x.Id == seed.EventIds[0], timeout.Token)).Status);
    }

    [Fact]
    public async Task Crash_after_publish_before_complete_retries_delivery_but_consumer_effect_is_idempotent()
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var now = DateTimeOffset.UtcNow;
        var seed = await SeedMessagesAsync(1, now, timeout.Token);
        var clock = new ManualTimeProvider(now);
        var publisher = new ConsumerPublisher(postgres);
        await using (var db = postgres.CreateContext())
        {
            var dispatcher = Dispatcher(db, publisher, clock, new ThrowAtOutboxCrash(OutboxCrashPoint.AfterPublish));
            await Assert.ThrowsAsync<SimulatedWorkerCrash>(() => dispatcher.DispatchOnceAsync(timeout.Token));
        }

        await using (var inspect = postgres.CreateContext(pooling: false))
        {
            var row = await inspect.OutboxMessages.SingleAsync(x => x.Id == seed.EventIds[0], timeout.Token);
            Assert.Equal(OutboxStatus.Processing, row.Status);
            Assert.Equal(1, row.AttemptCount);
            Assert.Equal(1, await inspect.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS \"Value\" FROM \"ConsumerEffects\"").SingleAsync(timeout.Token));
        }

        clock.Advance(Options.Lease + TimeSpan.FromSeconds(1));
        await using (var retryDb = postgres.CreateContext())
        {
            var result = await Dispatcher(retryDb, publisher, clock, new NoOutboxCrashHook()).DispatchOnceAsync(timeout.Token);
            Assert.Equal(1, result.Published);
            Assert.Equal(1, result.Completed);
        }
        Assert.Equal(2, publisher.Attempts);
        Assert.Equal(1, publisher.NewLogicalEffects);
        await using var final = postgres.CreateContext(pooling: false);
        Assert.Equal(1, await final.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS \"Value\" FROM \"ConsumerEffects\"").SingleAsync(timeout.Token));
        Assert.Equal(OutboxStatus.Completed, (await final.OutboxMessages.SingleAsync(x => x.Id == seed.EventIds[0], timeout.Token)).Status);
    }

    [Fact]
    public async Task Provider_failures_use_exponential_backoff_and_terminal_failed_state()
    {
        using var timeout = new CancellationTokenSource(Timeout);
        var now = DateTimeOffset.UtcNow;
        var seed = await SeedMessagesAsync(1, now, timeout.Token);
        var clock = new ManualTimeProvider(now);
        var publisher = new AlwaysFailPublisher("temporary provider outage");
        await using var db = postgres.CreateContext();
        var worker = Dispatcher(db, publisher, clock, new NoOutboxCrashHook());

        Assert.Equal(1, (await worker.DispatchOnceAsync(timeout.Token)).PublishFailures);
        var afterOne = await db.OutboxMessages.AsNoTracking().SingleAsync(x => x.Id == seed.EventIds[0], timeout.Token);
        Assert.Equal(OutboxStatus.Pending, afterOne.Status);
        Assert.Equal(1, afterOne.AttemptCount);
        AssertWithinPostgresPrecision(now.Add(Options.BaseBackoff), afterOne.NextAttemptAt);
        Assert.Equal("temporary provider outage", afterOne.LastError);
        Assert.Equal(0, (await worker.DispatchOnceAsync(timeout.Token)).Claimed); // Not due; no sleep-based assertion.

        clock.Advance(Options.BaseBackoff);
        Assert.Equal(1, (await worker.DispatchOnceAsync(timeout.Token)).PublishFailures);
        var afterTwo = await db.OutboxMessages.AsNoTracking().SingleAsync(x => x.Id == seed.EventIds[0], timeout.Token);
        Assert.Equal(2, afterTwo.AttemptCount);
        AssertWithinPostgresPrecision(clock.GetUtcNow().Add(Options.BaseBackoff * 2), afterTwo.NextAttemptAt);

        clock.Advance(Options.BaseBackoff * 2);
        Assert.Equal(1, (await worker.DispatchOnceAsync(timeout.Token)).PublishFailures);
        var terminal = await db.OutboxMessages.AsNoTracking().SingleAsync(x => x.Id == seed.EventIds[0], timeout.Token);
        Assert.Equal(OutboxStatus.Failed, terminal.Status);
        Assert.Equal(3, terminal.AttemptCount);
        Assert.Equal("temporary provider outage", terminal.LastError);
        Assert.Empty(await db.OutboxMessages.Where(x => x.Id == seed.EventIds[0] && x.Status != OutboxStatus.Failed).ToListAsync(timeout.Token));
    }

    private OutboxDispatcher Dispatcher(ValidationDbContext db, IOutboxPublisher publisher, ManualTimeProvider clock, IOutboxCrashHook hook) =>
        new(new EfOutboxStore(db), publisher, clock, Options, hook);

    private ServiceProvider CreateWorkerProvider(IOutboxPublisher publisher, ManualTimeProvider clock, IOutboxCrashHook hook)
    {
        var services = new ServiceCollection();
        services.AddValidationPersistence(postgres.ConnectionString);
        services.AddSingleton(publisher);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(hook);
        services.AddScoped(sp => new OutboxDispatcher(sp.GetRequiredService<IOutboxStore>(), sp.GetRequiredService<IOutboxPublisher>(),
            sp.GetRequiredService<TimeProvider>(), Options, sp.GetRequiredService<IOutboxCrashHook>()));
        return services.BuildServiceProvider();
    }

    private async Task<(Guid Org, Guid Owner, Guid Member, Guid Task)> SeedBusinessAsync(CancellationToken ct)
    {
        await postgres.ResetAsync();
        var org = Guid.NewGuid(); var owner = Guid.NewGuid(); var member = Guid.NewGuid(); var project = Guid.NewGuid(); var task = Guid.NewGuid();
        await using var db = postgres.CreateContext();
        db.Organizations.Add(new Organization(org, "Outbox business"));
        db.Memberships.AddRange(new Membership(org, owner, Guid.NewGuid(), "Owner"), new Membership(org, member, Guid.NewGuid()));
        db.Projects.Add(new WorkProject(org, project, "Outbox project"));
        db.Tasks.Add(new WorkTask(org, project, task, member, TaskState.Todo));
        await db.SaveChangesAsync(ct);
        return (org, owner, member, task);
    }

    private async Task<(Guid Org, Guid Member, IReadOnlyList<Guid> EventIds)> SeedMessagesAsync(int count, DateTimeOffset now, CancellationToken ct)
    {
        await postgres.ResetAsync();
        var org = Guid.NewGuid(); var member = Guid.NewGuid();
        await using var db = postgres.CreateContext();
        db.Organizations.Add(new Organization(org, "Outbox reliability"));
        db.Memberships.Add(new Membership(org, member, Guid.NewGuid(), "Owner"));
        var messages = Enumerable.Range(0, count).Select(_ => new OutboxMessage(org, member, now)).ToArray();
        db.OutboxMessages.AddRange(messages);
        await db.SaveChangesAsync(ct);
        return (org, member, messages.Select(x => x.Id).ToArray());
    }

    private static async Task<int> BackendPidAsync(ValidationDbContext db, CancellationToken ct) =>
        await db.Database.SqlQueryRaw<int>("SELECT pg_backend_pid() AS \"Value\"").SingleAsync(ct);

    private static void AssertWithinPostgresPrecision(DateTimeOffset expected, DateTimeOffset actual) =>
        Assert.InRange(Math.Abs((expected - actual).Ticks), 0, 10); // PostgreSQL timestamptz stores microsecond precision.

    private async Task<bool> TransactionIsClosedAsync(int pid, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT xact_start IS NULL FROM pg_stat_activity WHERE pid = @pid", connection);
        command.Parameters.AddWithValue("pid", pid);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    private sealed class ForcedRollback : Exception;
    private sealed class SimulatedWorkerCrash : Exception;
    private enum OutboxCrashPoint { AfterClaim, AfterPublish }
    private sealed class ThrowAtOutboxCrash(OutboxCrashPoint point) : IOutboxCrashHook
    {
        public Task AfterClaimAsync(OutboxClaim message, CancellationToken cancellationToken) =>
            point == OutboxCrashPoint.AfterClaim ? Task.FromException(new SimulatedWorkerCrash()) : Task.CompletedTask;
        public Task AfterPublishBeforeCompleteAsync(OutboxClaim message, CancellationToken cancellationToken) =>
            point == OutboxCrashPoint.AfterPublish ? Task.FromException(new SimulatedWorkerCrash()) : Task.CompletedTask;
    }

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan span) => _now = _now.Add(span);
    }

    private sealed class GatedPublisher : IOutboxPublisher
    {
        private int _count;
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<Guid> EventIds { get; } = [];
        public async Task PublishAsync(OutboxClaim message, CancellationToken cancellationToken)
        {
            lock (EventIds) EventIds.Add(message.EventId);
            var count = Interlocked.Increment(ref _count);
            _first.TrySetResult();
            if (count == 2) _both.TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
        }
        public Task WaitForFirstPublishAsync(CancellationToken ct) => _first.Task.WaitAsync(ct);
        public Task WaitForTwoPublishesAsync(CancellationToken ct) => _both.Task.WaitAsync(ct);
        public void Release() => _release.TrySetResult();
    }

    private sealed class RecordingPublisher : IOutboxPublisher
    {
        public int Attempts { get; private set; }
        public Task PublishAsync(OutboxClaim message, CancellationToken cancellationToken) { Attempts++; return Task.CompletedTask; }
    }

    private sealed class ConsumerPublisher(PostgresFixture postgres) : IOutboxPublisher
    {
        public int Attempts { get; private set; }
        public int NewLogicalEffects { get; private set; }
        public async Task PublishAsync(OutboxClaim message, CancellationToken cancellationToken)
        {
            Attempts++;
            await using var db = postgres.CreateContext();
            if (await new EfIdempotentOutboxConsumer(db).HandleAsync(message, cancellationToken)) NewLogicalEffects++;
        }
    }

    private sealed class AlwaysFailPublisher(string failureMessage) : IOutboxPublisher
    {
        public Task PublishAsync(OutboxClaim message, CancellationToken cancellationToken) => Task.FromException(new InvalidOperationException(failureMessage));
    }
}
