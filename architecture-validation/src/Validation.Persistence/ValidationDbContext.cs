using Microsoft.EntityFrameworkCore;
using Validation.Domain;

namespace Validation.Persistence;

public sealed class ValidationDbContext(DbContextOptions<ValidationDbContext> options) : DbContext(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<WorkProject> Projects => Set<WorkProject>();
    public DbSet<WorkTask> Tasks => Set<WorkTask>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<AuditRecord> AuditRecords => Set<AuditRecord>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    internal DbSet<ProcessedOutboxEvent> ProcessedOutboxEvents => Set<ProcessedOutboxEvent>();
    internal DbSet<ConsumerEffect> ConsumerEffects => Set<ConsumerEffect>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Organization>(b =>
        {
            b.ToTable("Organizations"); b.HasKey(x => x.Id); b.Property(x => x.Name).IsRequired();
        });
        model.Entity<Membership>(b =>
        {
            b.ToTable("Memberships"); b.HasKey(x => new { x.OrganizationId, x.Id });
            b.HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique();
            b.HasIndex(x => new { x.OrganizationId, x.Role }).IsUnique()
                .HasFilter("\"State\" = 'Active' AND \"Role\" = 'Owner'");
            b.Property(x => x.State).HasConversion<string>(); b.Property(x => x.Role).IsRequired();
            b.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Invitation>(b =>
        {
            b.ToTable("Invitations"); b.HasKey(x => new { x.OrganizationId, x.Id });
            b.Property(x => x.State).HasConversion<string>(); b.Property(x => x.InvitedEmail).IsRequired();
            b.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.AcceptedMembershipId }).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<WorkProject>(b =>
        {
            b.ToTable("Projects"); b.HasKey(x => new { x.OrganizationId, x.Id });
            b.Property(x => x.State).HasConversion<string>();
            b.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<WorkTask>(b =>
        {
            b.ToTable("Tasks"); b.HasKey(x => new { x.OrganizationId, x.Id });
            b.Property(x => x.State).HasConversion<string>();
            b.HasOne<WorkProject>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.ProjectId }).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.AssigneeMembershipId }).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Comment>(b =>
        {
            b.ToTable("Comments"); b.HasKey(x => new { x.OrganizationId, x.Id });
            b.Property(x => x.Body).IsRequired();
            b.HasOne<WorkTask>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.TaskId }).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.AuthorMembershipId }).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<AuditRecord>(b =>
        {
            b.ToTable("AuditRecords", table => table.HasCheckConstraint("CK_AuditRecords_ScopeShape",
                "(\"Scope\" = 'Tenant' AND \"OrganizationId\" IS NOT NULL AND \"ActorMembershipId\" IS NOT NULL AND \"ActorUserId\" IS NULL) OR " +
                "(\"Scope\" = 'GlobalSecurity' AND \"OrganizationId\" IS NULL AND \"ActorMembershipId\" IS NULL AND \"ActorUserId\" IS NOT NULL)"));
            b.HasKey(x => x.Id); b.Property(x => x.Scope).HasConversion<string>();
            b.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.ActorMembershipId }).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Membership>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.SubjectMembershipId }).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<OutboxMessage>(b =>
        {
            b.ToTable("OutboxMessages"); b.HasKey(x => x.Id);
            b.Property(x => x.Status).HasConversion<string>();
            b.HasIndex(x => new { x.Status, x.NextAttemptAt });
            b.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ProcessedOutboxEvent>(b =>
        {
            b.ToTable("ProcessedOutboxEvents"); b.HasKey(x => x.EventId);
        });
        model.Entity<ConsumerEffect>(b =>
        {
            b.ToTable("ConsumerEffects"); b.HasKey(x => x.EventId);
        });
    }
}
