using WorkHub.Organization.Domain;
using OrganizationAggregate = WorkHub.Organization.Domain.Organization;

namespace WorkHub.Organization.Application;

public sealed record OrganizationView(Guid OrganizationId, string Name, string Slug, string Role, DateTime CreatedAtUtc);
public sealed record CreateOrganizationResult(OrganizationView? Organization, IReadOnlyDictionary<string, string[]> Errors)
{
    public bool Succeeded => Organization is not null;
}

public interface IOrganizationStore
{
    Task<bool> TryCreateWithOwnerAsync(OrganizationAggregate organization, Membership owner, CancellationToken cancellationToken);
    Task<IReadOnlyList<OrganizationView>> GetMyOrganizationsAsync(Guid userId, CancellationToken cancellationToken);
    Task<OrganizationView?> GetDetailsAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);
}

public interface IOrganizationUseCases
{
    Task<CreateOrganizationResult> CreateAsync(Guid userId, string? name, CancellationToken cancellationToken);
    Task<IReadOnlyList<OrganizationView>> GetMyOrganizationsAsync(Guid userId, CancellationToken cancellationToken);
    Task<OrganizationView?> GetDetailsAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);
}

public sealed record ActiveOrganizationMembership(Guid MembershipId, Guid OrganizationId, Guid UserId, string Role);

/// <summary>Read-only public contract for other modules to verify tenant membership without sharing Organization ORM models.</summary>
public interface IOrganizationMembershipQueries
{
    Task<ActiveOrganizationMembership?> FindActiveAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);
}

public sealed class OrganizationApplicationService(IOrganizationStore store) : IOrganizationUseCases
{
    public async Task<CreateOrganizationResult> CreateAsync(Guid userId, string? name, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
            return Invalid("userId", "Authenticated user is required.");
        if (!OrganizationName.TryCreate(name, out var organizationName))
            return Invalid("name", $"Name is required and must be at most {OrganizationName.MaximumLength} characters.");

        for (var ordinal = 1; ordinal <= 10_000; ordinal++)
        {
            var now = DateTime.UtcNow;
            var organization = OrganizationAggregate.Create(
                organizationName!, OrganizationSlug.FromName(organizationName!, ordinal), now);
            var owner = Membership.Create(organization.Id, userId, OrganizationRole.Owner, now);
            if (await store.TryCreateWithOwnerAsync(organization, owner, cancellationToken))
            {
                return new CreateOrganizationResult(ToView(organization, owner.Role), new Dictionary<string, string[]>());
            }
        }

        return Invalid("name", "A unique organization slug could not be generated.");
    }

    public Task<IReadOnlyList<OrganizationView>> GetMyOrganizationsAsync(Guid userId, CancellationToken cancellationToken) =>
        userId == Guid.Empty
            ? Task.FromResult<IReadOnlyList<OrganizationView>>(Array.Empty<OrganizationView>())
            : store.GetMyOrganizationsAsync(userId, cancellationToken);

    public Task<OrganizationView?> GetDetailsAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        organizationId == Guid.Empty || userId == Guid.Empty
            ? Task.FromResult<OrganizationView?>(null)
            : store.GetDetailsAsync(organizationId, userId, cancellationToken);

    private static CreateOrganizationResult Invalid(string key, string message) =>
        new(null, new Dictionary<string, string[]> { [key] = [message] });

    private static OrganizationView ToView(OrganizationAggregate organization, OrganizationRole role) =>
        new(organization.Id, organization.Name.Value, organization.Slug.Value, role.ToString(), organization.CreatedAtUtc);
}
