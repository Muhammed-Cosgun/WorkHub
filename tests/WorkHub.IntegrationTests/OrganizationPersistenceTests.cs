using System.Data.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WorkHub.Organization.Application;
using WorkHub.Organization.Domain;
using WorkHub.Persistence;
using WorkHub.Persistence.Identity;
using Xunit;

namespace WorkHub.IntegrationTests;

public sealed class OrganizationPersistenceTests(PostgresIdentityFixture fixture) : IClassFixture<PostgresIdentityFixture>
{
    [RequiresDockerFact]
    public async Task Migration_creates_organization_membership_tables_and_tenant_indexes()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkHubDbContext>();
        var applied = await db.Database.GetAppliedMigrationsAsync();
        await db.Database.OpenConnectionAsync();
        var connection = db.Database.GetDbConnection();
        var tables = await ReadColumnAsync(connection, "SELECT table_name FROM information_schema.tables WHERE table_schema='public' AND table_type='BASE TABLE'");
        var indexes = await ReadColumnAsync(connection, "SELECT indexdef FROM pg_indexes WHERE schemaname='public' AND tablename IN ('organizations','memberships')");

        Assert.Contains(applied, value => value.Contains("IdentityInitial", StringComparison.Ordinal));
        Assert.Contains(applied, value => value.Contains("OrganizationInitial", StringComparison.Ordinal));
        Assert.Contains(tables, value => value == "organizations");
        Assert.Contains(tables, value => value == "memberships");
        Assert.Contains(indexes, value => value.Contains("ux_organizations_slug", StringComparison.Ordinal));
        Assert.Contains(indexes, value => value.Contains("ux_memberships_organization_user", StringComparison.Ordinal));
        Assert.Contains(indexes, value => value.Contains("ux_memberships_organization_id", StringComparison.Ordinal));
    }

    [RequiresDockerFact]
    public async Task Organization_and_initial_owner_are_persisted_atomically_and_slug_collision_gets_alternative()
    {
        using var scope = fixture.Services.CreateScope();
        var services = scope.ServiceProvider;
        var userManager = services.GetRequiredService<UserManager<WorkHubIdentityUser>>();
        var email = $"org-{Guid.NewGuid():N}@example.test";
        var user = new WorkHubIdentityUser { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = "Owner", LockoutEnabled = true };
        Assert.True((await userManager.CreateAsync(user, "ValidPassword!234")).Succeeded);
        var useCases = new OrganizationApplicationService(services.GetRequiredService<IOrganizationStore>());

        var first = await useCases.CreateAsync(user.Id, "A Unique Organization", CancellationToken.None);
        var second = await useCases.CreateAsync(user.Id, "A Unique Organization", CancellationToken.None);
        var memberships = await services.GetRequiredService<WorkHubDbContext>().Set<Membership>()
            .Where(membership => membership.UserId == user.Id).ToListAsync();

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal("a-unique-organization", first.Organization!.Slug);
        Assert.Equal("a-unique-organization-2", second.Organization!.Slug);
        Assert.Equal(nameof(OrganizationRole.Owner), first.Organization.Role);
        Assert.Equal(2, memberships.Count);
        Assert.All(memberships, membership => Assert.Equal(OrganizationRole.Owner, membership.Role));
    }

    [RequiresDockerFact]
    public async Task Failed_owner_insert_rolls_back_organization_and_duplicate_membership_is_database_rejected()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkHubDbContext>();
        var store = scope.ServiceProvider.GetRequiredService<IOrganizationStore>();
        var now = DateTime.UtcNow;
        var failedOrganization = WorkHub.Organization.Domain.Organization.Create(
            OrganizationName.FromPersistence("Rollback Organization"), OrganizationSlug.FromPersistence("rollback-organization"), now);
        var missingUserMembership = Membership.Create(failedOrganization.Id, Guid.NewGuid(), OrganizationRole.Owner, now);

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            store.TryCreateWithOwnerAsync(failedOrganization, missingUserMembership, CancellationToken.None));
        Assert.False(await db.Set<WorkHub.Organization.Domain.Organization>().AnyAsync(org => org.Id == failedOrganization.Id));
        Assert.False(await db.Set<Membership>().AnyAsync(membership => membership.OrganizationId == failedOrganization.Id));

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<WorkHubIdentityUser>>();
        var email = $"duplicate-membership-{Guid.NewGuid():N}@example.test";
        var user = new WorkHubIdentityUser { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = "Member", LockoutEnabled = true };
        Assert.True((await userManager.CreateAsync(user, "ValidPassword!234")).Succeeded);
        var organization = WorkHub.Organization.Domain.Organization.Create(
            OrganizationName.FromPersistence("Duplicate Membership"), OrganizationSlug.FromPersistence("duplicate-membership"), now);
        var owner = Membership.Create(organization.Id, user.Id, OrganizationRole.Owner, now);
        Assert.True(await store.TryCreateWithOwnerAsync(organization, owner, CancellationToken.None));

        var duplicate = Membership.Create(organization.Id, user.Id, OrganizationRole.Member, now);
        db.Add(duplicate);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.Set<Membership>().CountAsync(membership => membership.OrganizationId == organization.Id));
    }

    private static async Task<IReadOnlyList<string>> ReadColumnAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }
}
