using WorkHub.Organization.Domain;

namespace WorkHub.Organization.UnitTests;

public sealed class OrganizationDomainTests
{
    [Fact]
    public void Organization_name_is_trimmed_and_rejects_empty_or_overlong_values()
    {
        Assert.True(OrganizationName.TryCreate("  Work Hub  ", out var name));
        Assert.Equal("Work Hub", name!.Value);
        Assert.False(OrganizationName.TryCreate("  ", out _));
        Assert.False(OrganizationName.TryCreate(new string('x', OrganizationName.MaximumLength + 1), out _));
    }

    [Theory]
    [InlineData("İstanbul Çalışma Şirketi", "istanbul-calisma-sirketi")]
    [InlineData("  R&D / Tools! ", "r-d-tools")]
    [InlineData("東京", "organization")]
    public void Slug_is_normalized_deterministically(string input, string expected)
    {
        Assert.True(OrganizationName.TryCreate(input, out var name));
        Assert.Equal(expected, OrganizationSlug.FromName(name!).Value);
        Assert.Equal(expected + "-2", OrganizationSlug.FromName(name!, 2).Value);
    }

    [Fact]
    public void First_membership_can_be_created_as_active_owner()
    {
        var now = DateTime.UtcNow;
        var membership = Membership.Create(Guid.NewGuid(), Guid.NewGuid(), OrganizationRole.Owner, now);

        Assert.Equal(OrganizationRole.Owner, membership.Role);
        Assert.Equal(MembershipStatus.Active, membership.Status);
        Assert.Equal(now, membership.JoinedAtUtc);
    }

    [Fact]
    public void Membership_rejects_non_utc_time_and_empty_ids()
    {
        Assert.Throws<ArgumentException>(() => Membership.Create(Guid.NewGuid(), Guid.NewGuid(), OrganizationRole.Owner,
            DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified)));
        Assert.Throws<ArgumentException>(() => Membership.Create(Guid.Empty, Guid.NewGuid(), OrganizationRole.Owner, DateTime.UtcNow));
    }

    [Fact]
    public void Duplicate_membership_policy_uses_organization_and_user_natural_key()
    {
        var organizationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var existing = Membership.Create(organizationId, userId, OrganizationRole.Owner, DateTime.UtcNow);
        var duplicate = Membership.Create(organizationId, userId, OrganizationRole.Member, DateTime.UtcNow);
        var otherOrganization = Membership.Create(Guid.NewGuid(), userId, OrganizationRole.Member, DateTime.UtcNow);

        Assert.True(MembershipUniquenessPolicy.HasDuplicate([existing], duplicate));
        Assert.False(MembershipUniquenessPolicy.HasDuplicate([existing], otherOrganization));
    }
}
