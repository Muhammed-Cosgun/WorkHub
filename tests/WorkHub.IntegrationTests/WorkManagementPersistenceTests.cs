using System.Data.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WorkHub.Organization.Application;
using WorkHub.Organization.Domain;
using WorkHub.Persistence;
using WorkHub.Persistence.Identity;
using WorkHub.WorkManagement.Application;
using WorkHub.WorkManagement.Domain;
using Xunit;
using ProjectAggregate = WorkHub.WorkManagement.Domain.Project;
using TaskAggregate = WorkHub.WorkManagement.Domain.TaskItem;
using WorkTaskStatus = WorkHub.WorkManagement.Domain.TaskStatus;

namespace WorkHub.IntegrationTests;

public sealed class WorkManagementPersistenceTests(PostgresIdentityFixture fixture) : IClassFixture<PostgresIdentityFixture>
{
    [RequiresDockerFact]
    public async Task Work_management_migration_creates_tenant_keys_constraints_and_indexes()
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkHubDbContext>();
        var migrations = await db.Database.GetAppliedMigrationsAsync();
        await db.Database.OpenConnectionAsync();
        var connection = db.Database.GetDbConnection();
        var tables = await ReadColumnAsync(connection, "SELECT table_name FROM information_schema.tables WHERE table_schema='public' AND table_type='BASE TABLE'");
        var constraints = await ReadColumnAsync(connection, "SELECT conname FROM pg_constraint WHERE connamespace='public'::regnamespace");
        var indexes = await ReadColumnAsync(connection, "SELECT indexdef FROM pg_indexes WHERE schemaname='public' AND tablename IN ('projects','tasks')");

        Assert.Contains(migrations, name => name.Contains("WorkManagementInitial", StringComparison.Ordinal));
        Assert.Contains(tables, table => table == "projects");
        Assert.Contains(tables, table => table == "tasks");
        Assert.Contains(constraints, name => name == "fk_tasks_projects_organization_project");
        Assert.Contains(constraints, name => name == "fk_tasks_memberships_organization_assignee");
        Assert.Contains(indexes, index => index.Contains("ix_projects_organization_status", StringComparison.Ordinal));
        Assert.Contains(indexes, index => index.Contains("ix_tasks_org_project_status", StringComparison.Ordinal));
        Assert.Contains(indexes, index => index.Contains("ix_tasks_org_assignee", StringComparison.Ordinal));
    }

    [RequiresDockerFact]
    public async Task Composite_foreign_keys_reject_cross_tenant_project_and_assignee_references()
    {
        var (orgA, userA, memberA, projectA) = await CreateTenantAsync("composite-a");
        var (orgB, userB, memberB, projectB) = await CreateTenantAsync("composite-b");
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkHubDbContext>();
        var store = scope.ServiceProvider.GetRequiredService<IWorkManagementStore>();

        var valid = TaskAggregate.Create(orgA, projectA, TaskTitle.FromPersistence("Valid tenant task"), null,
            userA, memberA, TaskPriority.Medium, DateTime.UtcNow);
        Assert.NotNull(await store.CreateTaskAsync(valid, memberA, CancellationToken.None));

        var crossProject = TaskAggregate.Create(orgB, projectA, TaskTitle.FromPersistence("Cross project"), null,
            userB, null, TaskPriority.Medium, DateTime.UtcNow);
        db.Add(crossProject);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        var crossAssignee = TaskAggregate.Create(orgB, projectB, TaskTitle.FromPersistence("Cross assignee"), null,
            userB, memberA, TaskPriority.Medium, DateTime.UtcNow);
        db.Add(crossAssignee);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        var missingAssignee = TaskAggregate.Create(orgB, projectB, TaskTitle.FromPersistence("Missing assignee"), null,
            userB, Guid.NewGuid(), TaskPriority.Medium, DateTime.UtcNow);
        db.Add(missingAssignee);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        Assert.Equal(1, await db.Set<TaskAggregate>().CountAsync(task => task.OrganizationId == orgA));
        Assert.Equal(0, await db.Set<TaskAggregate>().CountAsync(task => task.OrganizationId == orgB));
        Assert.NotEqual(memberB, memberA);
    }

    [RequiresDockerFact]
    public async Task Task_queries_are_tenant_scoped_and_optimistic_version_rejects_stale_updates()
    {
        var (organizationId, userId, membershipId, projectId) = await CreateTenantAsync("concurrency");
        using (var createScope = fixture.Services.CreateScope())
        {
            var store = createScope.ServiceProvider.GetRequiredService<IWorkManagementStore>();
            var task = TaskAggregate.Create(organizationId, projectId, TaskTitle.FromPersistence("Concurrency"), null,
                userId, null, TaskPriority.Medium, DateTime.UtcNow);
            Assert.NotNull(await store.CreateTaskAsync(task, membershipId, CancellationToken.None));
        }

        using var scopeA = fixture.Services.CreateScope();
        using var scopeB = fixture.Services.CreateScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<WorkHubDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<WorkHubDbContext>();
        var first = await dbA.Set<TaskAggregate>().SingleAsync(task => task.OrganizationId == organizationId);
        var stale = await dbB.Set<TaskAggregate>().SingleAsync(task => task.OrganizationId == organizationId);
        first.ChangeStatus(WorkTaskStatus.Done, DateTime.UtcNow);
        stale.Update("Stale overwrite", null, TaskPriority.High, DateTime.UtcNow);
        await dbA.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => dbB.SaveChangesAsync());

        var storeA = scopeA.ServiceProvider.GetRequiredService<IWorkManagementStore>();
        var visible = await storeA.GetTasksAsync(organizationId, projectId, CancellationToken.None);
        var hidden = await storeA.GetTasksAsync(Guid.NewGuid(), projectId, CancellationToken.None);
        Assert.Single(visible);
        Assert.Equal("Done", visible[0].Status);
        Assert.Empty(hidden);
    }

    private async Task<(Guid OrganizationId, Guid UserId, Guid MembershipId, Guid ProjectId)> CreateTenantAsync(string prefix)
    {
        using var scope = fixture.Services.CreateScope();
        var services = scope.ServiceProvider;
        var userManager = services.GetRequiredService<UserManager<WorkHubIdentityUser>>();
        var email = $"{prefix}-{Guid.NewGuid():N}@example.test";
        var user = new WorkHubIdentityUser { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = prefix, LockoutEnabled = true };
        Assert.True((await userManager.CreateAsync(user, "ValidPassword!234")).Succeeded);
        var organizationStore = services.GetRequiredService<IOrganizationStore>();
        var name = OrganizationName.FromPersistence($"{prefix}-{Guid.NewGuid():N}");
        var slug = OrganizationSlug.FromName(name);
        var organization = WorkHub.Organization.Domain.Organization.Create(name, slug, DateTime.UtcNow);
        var membership = Membership.Create(organization.Id, user.Id, OrganizationRole.Owner, DateTime.UtcNow);
        Assert.True(await organizationStore.TryCreateWithOwnerAsync(organization, membership, CancellationToken.None));
        var projectStore = services.GetRequiredService<IWorkManagementStore>();
        var project = ProjectAggregate.Create(organization.Id, ProjectName.FromPersistence("Tenant Project"), null, DateTime.UtcNow);
        var createdProject = await projectStore.CreateProjectAsync(project, membership.Id, CancellationToken.None);
        return (organization.Id, user.Id, membership.Id, createdProject.ProjectId);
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
