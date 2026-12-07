namespace WorkHub.Organization.Domain;

public enum OrganizationRole
{
    Owner = 0,
    Admin = 1,
    Member = 2
}

public enum MembershipStatus
{
    Active = 0,
    Revoked = 1
}

/// <summary>Aggregate root for a single user's participation in an organization.</summary>
public sealed class Membership
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid UserId { get; private set; }
    public OrganizationRole Role { get; private set; }
    public MembershipStatus Status { get; private set; }
    public DateTime JoinedAtUtc { get; private set; }

    private Membership() { }

    public static Membership Create(
        Guid organizationId,
        Guid userId,
        OrganizationRole role,
        DateTime joinedAtUtc)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("Organization id is required.", nameof(organizationId));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User id is required.", nameof(userId));
        }

        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role));
        }

        if (joinedAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Join time must be UTC.", nameof(joinedAtUtc));
        }

        return new Membership
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            UserId = userId,
            Role = role,
            Status = MembershipStatus.Active,
            JoinedAtUtc = joinedAtUtc
        };
    }
}

/// <summary>Checks the natural organization/user key across independent Membership aggregates.</summary>
public static class MembershipUniquenessPolicy
{
    public static bool HasDuplicate(IEnumerable<Membership> memberships, Membership candidate)
    {
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(candidate);

        return memberships.Any(existing =>
            existing.OrganizationId == candidate.OrganizationId
            && existing.UserId == candidate.UserId);
    }
}
