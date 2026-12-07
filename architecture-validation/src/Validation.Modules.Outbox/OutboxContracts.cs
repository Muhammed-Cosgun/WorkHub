namespace Validation.Modules.Outbox;

public interface IOutboxWriter
{
    Task AppendMembershipRevokedAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
    Task AppendOwnerTransferredAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
    Task AppendInvitationAcceptedAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
    Task AppendMembershipRoleChangedAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
}

public sealed record OutboxClaim(Guid EventId, Guid OrganizationId, Guid MembershipId, string EventType,
    Guid ClaimToken, int AttemptCount, DateTimeOffset LockedUntil);

public interface IOutboxStore
{
    Task<IReadOnlyList<OutboxClaim>> ClaimDueAsync(int batchSize, DateTimeOffset now, TimeSpan lease,
        int maximumAttempts, CancellationToken cancellationToken);
    Task<bool> CompleteAsync(Guid eventId, Guid claimToken, CancellationToken cancellationToken);
    Task<bool> FailAsync(OutboxClaim claim, DateTimeOffset now, TimeSpan baseBackoff, int maximumAttempts,
        string error, CancellationToken cancellationToken);
}

public interface IOutboxPublisher
{
    Task PublishAsync(OutboxClaim message, CancellationToken cancellationToken);
}

public interface IIdempotentOutboxConsumer
{
    Task<bool> HandleAsync(OutboxClaim message, CancellationToken cancellationToken);
}

// Spike-only hooks make process-death windows deterministic; a hook exception deliberately leaves the lease untouched.
public interface IOutboxCrashHook
{
    Task AfterClaimAsync(OutboxClaim message, CancellationToken cancellationToken);
    Task AfterPublishBeforeCompleteAsync(OutboxClaim message, CancellationToken cancellationToken);
}

public sealed class NoOutboxCrashHook : IOutboxCrashHook
{
    public Task AfterClaimAsync(OutboxClaim message, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task AfterPublishBeforeCompleteAsync(OutboxClaim message, CancellationToken cancellationToken) => Task.CompletedTask;
}
