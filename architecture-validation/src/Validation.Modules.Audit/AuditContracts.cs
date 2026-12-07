namespace Validation.Modules.Audit;

public sealed record AuditEntry(Guid Id, string Scope, Guid? OrganizationId, Guid? ActorMembershipId, Guid? ActorUserId, string Action);

public interface IAuditWriter
{
    Task WriteMembershipRevokedAsync(Guid organizationId, Guid actorMembershipId, Guid subjectMembershipId, CancellationToken cancellationToken);
    Task WriteOwnerTransferredAsync(Guid organizationId, Guid oldOwnerMembershipId, Guid newOwnerMembershipId, CancellationToken cancellationToken);
    Task WriteMembershipRoleChangedAsync(Guid organizationId, Guid actorMembershipId, Guid subjectMembershipId, CancellationToken cancellationToken);
    Task WriteGlobalSecurityAsync(Guid actorUserId, string action, CancellationToken cancellationToken);
}

public interface IAuditReader
{
    Task<IReadOnlyList<AuditEntry>> GetTenantRecordsAsync(Guid organizationId, CancellationToken cancellationToken);
    Task<IReadOnlyList<AuditEntry>> GetGlobalSecurityRecordsAsync(CancellationToken cancellationToken);
}
