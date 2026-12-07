using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using WorkHub.Persistence.Identity;
using WorkHub.Organization.Domain;

namespace WorkHub.Persistence;

/// <summary>
/// Single scoped EF Core context. Persistence owns Identity model configuration and migrations;
/// other module mappings are added through their persistence-owned mapping groups.
/// </summary>
public sealed class WorkHubDbContext(DbContextOptions<WorkHubDbContext> options)
    : IdentityDbContext<WorkHubIdentityUser, IdentityRole<Guid>, Guid>(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<WorkHubIdentityUser>()
            .Property(user => user.DisplayName)
            .HasMaxLength(100)
            .IsRequired();
        builder.Entity<WorkHubIdentityUser>()
            .HasIndex(user => user.NormalizedEmail)
            .IsUnique()
            .HasDatabaseName("EmailIndex");
        builder.ApplyConfigurationsFromAssembly(typeof(WorkHubDbContext).Assembly);
    }
}
