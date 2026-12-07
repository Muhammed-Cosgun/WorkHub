using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkHub.WorkManagement.Domain;
using ProjectAggregate = WorkHub.WorkManagement.Domain.Project;
using TaskAggregate = WorkHub.WorkManagement.Domain.TaskItem;

namespace WorkHub.Persistence.WorkManagement;

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<ProjectAggregate>
{
    public void Configure(EntityTypeBuilder<ProjectAggregate> builder)
    {
        builder.ToTable("projects", table => table.HasCheckConstraint("ck_projects_status", "status IN (0, 1)"));
        builder.HasKey(project => new { project.OrganizationId, project.Id });
        builder.Property(project => project.Id).HasColumnName("id");
        builder.Property(project => project.OrganizationId).HasColumnName("organization_id");
        builder.Property(project => project.Name).HasColumnName("name").HasMaxLength(ProjectName.MaximumLength)
            .HasConversion(value => value.Value, value => ProjectName.FromPersistence(value)).IsRequired();
        builder.Property(project => project.Description).HasColumnName("description").HasMaxLength(4000);
        builder.Property(project => project.CreatedAtUtc).HasColumnName("created_at_utc");
        builder.Property(project => project.UpdatedAtUtc).HasColumnName("updated_at_utc");
        builder.Property(project => project.Status).HasColumnName("status").HasConversion<int>();
        builder.HasOne<WorkHub.Organization.Domain.Organization>().WithMany()
            .HasForeignKey(project => project.OrganizationId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_projects_organizations_organization_id");
        builder.HasIndex(project => new { project.OrganizationId, project.Status }).HasDatabaseName("ix_projects_organization_status");
        builder.HasIndex(project => new { project.OrganizationId, project.Name }).HasDatabaseName("ix_projects_organization_name");
    }
}

internal sealed class TaskItemConfiguration : IEntityTypeConfiguration<TaskAggregate>
{
    public void Configure(EntityTypeBuilder<TaskAggregate> builder)
    {
        builder.ToTable("tasks", table =>
        {
            table.HasCheckConstraint("ck_tasks_status", "status IN (0, 1, 2)");
            table.HasCheckConstraint("ck_tasks_priority", "priority IN (0, 1, 2, 3)");
            table.HasCheckConstraint("ck_tasks_version", "version > 0");
        });
        builder.HasKey(task => new { task.OrganizationId, task.Id });
        builder.Property(task => task.Id).HasColumnName("id");
        builder.Property(task => task.OrganizationId).HasColumnName("organization_id");
        builder.Property(task => task.ProjectId).HasColumnName("project_id");
        builder.Property(task => task.Title).HasColumnName("title").HasMaxLength(TaskTitle.MaximumLength)
            .HasConversion(value => value.Value, value => TaskTitle.FromPersistence(value)).IsRequired();
        builder.Property(task => task.Description).HasColumnName("description").HasMaxLength(10000);
        builder.Property(task => task.Status).HasColumnName("status").HasConversion<int>();
        builder.Property(task => task.Priority).HasColumnName("priority").HasConversion<int>();
        builder.Property(task => task.CreatedAtUtc).HasColumnName("created_at_utc");
        builder.Property(task => task.UpdatedAtUtc).HasColumnName("updated_at_utc");
        builder.Property(task => task.CreatedByUserId).HasColumnName("created_by_user_id");
        builder.Property(task => task.AssigneeMembershipId).HasColumnName("assignee_membership_id");
        builder.Property(task => task.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasOne<ProjectAggregate>().WithMany().HasForeignKey(task => new { task.OrganizationId, task.ProjectId })
            .HasPrincipalKey(project => new { project.OrganizationId, project.Id })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_tasks_projects_organization_project");
        builder.HasOne<WorkHub.Organization.Domain.Membership>().WithMany()
            .HasForeignKey(task => new { task.OrganizationId, task.AssigneeMembershipId })
            .HasPrincipalKey(membership => new { membership.OrganizationId, membership.Id })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_tasks_memberships_organization_assignee");
        builder.HasOne<WorkHub.Persistence.Identity.WorkHubIdentityUser>().WithMany()
            .HasForeignKey(task => task.CreatedByUserId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_tasks_users_created_by");
        builder.HasIndex(task => new { task.OrganizationId, task.ProjectId, task.Status }).HasDatabaseName("ix_tasks_org_project_status");
        builder.HasIndex(task => new { task.OrganizationId, task.AssigneeMembershipId }).HasDatabaseName("ix_tasks_org_assignee");
    }
}
