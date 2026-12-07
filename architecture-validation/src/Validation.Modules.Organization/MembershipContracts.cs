namespace Validation.Modules.Organization;

public enum RequestedInvitationRole { Member, Admin, Owner }

public sealed record LockedMembership(Guid OrganizationId, Guid MembershipId, Guid UserId, string Role, string State);
public sealed record MembershipSnapshot(Guid OrganizationId, Guid MembershipId, Guid UserId, string Role, string State);

public interface IMembershipStore
{
    Task LockOrganizationAsync(Guid organizationId, CancellationToken cancellationToken);
    Task<LockedMembership?> LockMembershipAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
    Task<MembershipSnapshot?> FindMembershipAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
    Task<LockedMembership?> LockMembershipByUserAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);
    Task RevokeAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
    Task TransferOwnerRolesAsync(Guid organizationId, Guid oldOwnerMembershipId, Guid newOwnerMembershipId, CancellationToken cancellationToken);
    Task<Guid> CreateMembershipAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);
    Task ReactivateMembershipAsMemberAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
    Task ChangeAdminToMemberAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
}

public sealed record LockedInvitation(Guid OrganizationId, Guid InvitationId, string InvitedEmail, string State, Guid? AcceptedByUserId, Guid? AcceptedMembershipId);

public interface IInvitationStore
{
    Task<Guid> CreatePendingAsync(Guid organizationId, string email, CancellationToken cancellationToken);
    Task<LockedInvitation?> LockInvitationAsync(Guid organizationId, Guid invitationId, CancellationToken cancellationToken);
    Task MarkAcceptedAsync(Guid organizationId, Guid invitationId, Guid userId, Guid membershipId, CancellationToken cancellationToken);
}
