using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using WorkHub.Organization.Application;
using WorkHub.Organization.Domain;
using OrganizationAggregate = WorkHub.Organization.Domain.Organization;

namespace WorkHub.Persistence.Organization;

internal sealed class EfOrganizationStore(WorkHubDbContext dbContext) : IOrganizationStore, IOrganizationMembershipQueries
{
    public async Task<bool> TryCreateWithOwnerAsync(
        OrganizationAggregate organization,
        Membership owner,
        CancellationToken cancellationToken)
    {
        if (organization.Id != owner.OrganizationId)
            throw new ArgumentException("Owner membership must belong to the organization.", nameof(owner));
        if (owner.Role != OrganizationRole.Owner || owner.Status != MembershipStatus.Active)
            throw new ArgumentException("Initial membership must be an active Owner.", nameof(owner));

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            dbContext.Add(organization);
            dbContext.Add(owner);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (IsSlugConflict(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return false;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<IReadOnlyList<OrganizationView>> GetMyOrganizationsAsync(Guid userId, CancellationToken cancellationToken) =>
        await (from membership in dbContext.Set<Membership>().AsNoTracking()
               join organization in dbContext.Set<OrganizationAggregate>().AsNoTracking()
                   on membership.OrganizationId equals organization.Id
               where membership.UserId == userId && membership.Status == MembershipStatus.Active
               orderby organization.Name
               select new OrganizationView(organization.Id, organization.Name.Value, organization.Slug.Value,
                   membership.Role.ToString(), organization.CreatedAtUtc))
            .ToListAsync(cancellationToken);

    public Task<OrganizationView?> GetDetailsAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        (from membership in dbContext.Set<Membership>().AsNoTracking()
         join organization in dbContext.Set<OrganizationAggregate>().AsNoTracking()
             on membership.OrganizationId equals organization.Id
         where organization.Id == organizationId
               && membership.UserId == userId
               && membership.Status == MembershipStatus.Active
         select new OrganizationView(organization.Id, organization.Name.Value, organization.Slug.Value,
             membership.Role.ToString(), organization.CreatedAtUtc))
        .SingleOrDefaultAsync(cancellationToken);

    public Task<ActiveOrganizationMembership?> FindActiveAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        dbContext.Set<Membership>().AsNoTracking()
            .Where(membership => membership.OrganizationId == organizationId
                                 && membership.UserId == userId
                                 && membership.Status == MembershipStatus.Active)
            .Select(membership => new ActiveOrganizationMembership(
                membership.Id, membership.OrganizationId, membership.UserId, membership.Role.ToString()))
            .SingleOrDefaultAsync(cancellationToken);

    private static bool IsSlugConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ux_organizations_slug"
        };
}
