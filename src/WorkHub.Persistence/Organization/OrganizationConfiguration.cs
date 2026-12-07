using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using WorkHub.Organization.Domain;
using OrganizationAggregate = WorkHub.Organization.Domain.Organization;

namespace WorkHub.Persistence.Organization;

internal sealed class OrganizationConfiguration : IEntityTypeConfiguration<OrganizationAggregate>
{
    public void Configure(EntityTypeBuilder<OrganizationAggregate> builder)
    {
        builder.ToTable("organizations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(OrganizationName.MaximumLength)
            .HasConversion(value => value.Value, value => OrganizationName.FromPersistence(value)).IsRequired();
        builder.Property(x => x.Slug).HasColumnName("slug").HasMaxLength(OrganizationSlug.MaximumLength)
            .HasConversion(value => value.Value, value => OrganizationSlug.FromPersistence(value)).IsRequired();
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.HasIndex(x => x.Slug).IsUnique().HasDatabaseName("ux_organizations_slug");
    }
}

internal sealed class MembershipConfiguration : IEntityTypeConfiguration<Membership>
{
    public void Configure(EntityTypeBuilder<Membership> builder)
    {
        builder.ToTable("memberships", table =>
        {
            table.HasCheckConstraint("ck_memberships_role", "role IN (0, 1, 2)");
            table.HasCheckConstraint("ck_memberships_status", "status IN (0, 1)");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.OrganizationId).HasColumnName("organization_id").IsRequired();
        builder.Property(x => x.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(x => x.Role).HasColumnName("role").HasConversion<int>().IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasConversion<int>().IsRequired();
        builder.Property(x => x.JoinedAtUtc).HasColumnName("joined_at_utc").IsRequired();
        builder.HasOne<OrganizationAggregate>().WithMany().HasForeignKey(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_memberships_organizations_organization_id");
        builder.HasOne<Identity.WorkHubIdentityUser>().WithMany().HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_memberships_users_user_id");
        builder.HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique().HasDatabaseName("ux_memberships_organization_user");
        builder.HasIndex(x => new { x.OrganizationId, x.Id }).IsUnique().HasDatabaseName("ux_memberships_organization_id");
        builder.HasIndex(x => x.OrganizationId).HasDatabaseName("ix_memberships_organization_id");
    }
}
