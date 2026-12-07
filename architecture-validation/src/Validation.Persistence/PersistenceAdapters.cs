using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Validation.Domain;
using Validation.Modules.Audit;
using Validation.Modules.Organization;
using Validation.Modules.Outbox;
using Validation.Modules.WorkManagement;
using Validation.Orchestration;

namespace Validation.Persistence;

public static class PersistenceRegistration
{
    public static IServiceCollection AddValidationPersistence(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<ValidationDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<IMembershipStore, EfMembershipStore>();
        services.AddScoped<IInvitationStore, EfInvitationStore>();
        services.AddScoped<ITaskAssignmentStore, EfTaskAssignmentStore>();
        services.AddScoped<ITenantWorkStore, EfTenantWorkStore>();
        services.AddScoped<IAuditWriter, EfAuditWriter>();
        services.AddScoped<IAuditReader, EfAuditReader>();
        services.AddScoped<IOutboxWriter, EfOutboxWriter>();
        services.AddScoped<IOutboxStore, EfOutboxStore>();
        services.AddScoped<IIdempotentOutboxConsumer, EfIdempotentOutboxConsumer>();
        services.AddScoped<ITransactionCoordinator, EfTransactionCoordinator>();
        return services;
    }
}

public sealed class EfMembershipStore(ValidationDbContext db) : IMembershipStore
{
    public async Task<MembershipSnapshot?> FindMembershipAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        return await db.Memberships.AsNoTracking()
            .Where(x => x.OrganizationId == organizationId && x.Id == membershipId)
            .Select(x => new MembershipSnapshot(x.OrganizationId, x.Id, x.UserId, x.Role, x.State.ToString()))
            .SingleOrDefaultAsync(cancellationToken);
    }
    public async Task LockOrganizationAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var count = await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT \"Id\" FROM \"Organizations\" WHERE \"Id\" = {organizationId} FOR UPDATE", cancellationToken);
        _ = count; // PostgreSQL reports SELECT row count as -1; existence is checked by the membership read.
    }

    public async Task<LockedMembership?> LockMembershipAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT \"Id\" FROM \"Memberships\" WHERE \"OrganizationId\" = {organizationId} AND \"Id\" = {membershipId} FOR UPDATE", cancellationToken);
        var member = await db.Memberships.SingleOrDefaultAsync(
            x => x.OrganizationId == organizationId && x.Id == membershipId, cancellationToken);
        return member is null ? null : new LockedMembership(member.OrganizationId, member.Id, member.UserId, member.Role, member.State.ToString());
    }

    public async Task<LockedMembership?> LockMembershipByUserAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        var membershipId = await db.Memberships.AsNoTracking()
            .Where(x => x.OrganizationId == organizationId && x.UserId == userId)
            .Select(x => (Guid?)x.Id).SingleOrDefaultAsync(cancellationToken);
        return membershipId is null ? null : await LockMembershipAsync(organizationId, membershipId.Value, cancellationToken);
    }

    public async Task RevokeAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        var member = await db.Memberships.SingleAsync(x => x.OrganizationId == organizationId && x.Id == membershipId, cancellationToken);
        member.Revoke();
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task TransferOwnerRolesAsync(Guid organizationId, Guid oldOwnerMembershipId, Guid newOwnerMembershipId, CancellationToken cancellationToken)
    {
        var oldOwner = await db.Memberships.SingleAsync(x => x.OrganizationId == organizationId && x.Id == oldOwnerMembershipId, cancellationToken);
        var newOwner = await db.Memberships.SingleAsync(x => x.OrganizationId == organizationId && x.Id == newOwnerMembershipId, cancellationToken);
        oldOwner.DemoteOwnerToAdmin();
        await db.SaveChangesAsync(cancellationToken);
        newOwner.PromoteToOwner();
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Guid> CreateMembershipAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        var membership = new Membership(organizationId, Guid.NewGuid(), userId);
        db.Memberships.Add(membership);
        await db.SaveChangesAsync(cancellationToken);
        return membership.Id;
    }

    public async Task ReactivateMembershipAsMemberAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        var membership = await db.Memberships.SingleAsync(x => x.OrganizationId == organizationId && x.Id == membershipId, cancellationToken);
        membership.ReactivateAsMember();
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ChangeAdminToMemberAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        var membership = await db.Memberships.SingleAsync(x => x.OrganizationId == organizationId && x.Id == membershipId, cancellationToken);
        membership.DemoteAdminToMember();
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class EfInvitationStore(ValidationDbContext db) : IInvitationStore
{
    public async Task<Guid> CreatePendingAsync(Guid organizationId, string email, CancellationToken cancellationToken)
    {
        var invitation = new Invitation(organizationId, Guid.NewGuid(), email);
        db.Invitations.Add(invitation);
        await db.SaveChangesAsync(cancellationToken);
        return invitation.Id;
    }

    public async Task<LockedInvitation?> LockInvitationAsync(Guid organizationId, Guid invitationId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT \"Id\" FROM \"Invitations\" WHERE \"OrganizationId\" = {organizationId} AND \"Id\" = {invitationId} FOR UPDATE", cancellationToken);
        var invitation = await db.Invitations.SingleOrDefaultAsync(
            x => x.OrganizationId == organizationId && x.Id == invitationId, cancellationToken);
        return invitation is null ? null : new LockedInvitation(invitation.OrganizationId, invitation.Id, invitation.InvitedEmail,
            invitation.State.ToString(), invitation.AcceptedByUserId, invitation.AcceptedMembershipId);
    }

    public async Task MarkAcceptedAsync(Guid organizationId, Guid invitationId, Guid userId, Guid membershipId, CancellationToken cancellationToken)
    {
        var invitation = await db.Invitations.SingleAsync(x => x.OrganizationId == organizationId && x.Id == invitationId, cancellationToken);
        invitation.Accept(userId, membershipId);
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class EfTaskAssignmentStore(ValidationDbContext db) : ITaskAssignmentStore
{
    public async Task AssignAsync(Guid organizationId, Guid taskId, Guid membershipId, CancellationToken cancellationToken)
    {
        var task = await db.Tasks.SingleAsync(x => x.OrganizationId == organizationId && x.Id == taskId, cancellationToken);
        task.AssignTo(membershipId);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> ClearOpenAssignmentsAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        var assigned = await db.Tasks.Where(x => x.OrganizationId == organizationId && x.AssigneeMembershipId == membershipId && x.State != TaskState.Done)
            .ToListAsync(cancellationToken);
        foreach (var task in assigned) task.ClearAssignee();
        await db.SaveChangesAsync(cancellationToken);
        return assigned.Count;
    }
}

public sealed class EfTenantWorkStore(ValidationDbContext db) : ITenantWorkStore
{
    public Task<TenantProjectView?> FindProjectAsync(Guid organizationId, Guid projectId, CancellationToken cancellationToken) =>
        db.Projects.AsNoTracking().Where(x => x.OrganizationId == organizationId && x.Id == projectId)
            .Select(x => new TenantProjectView(x.Id, x.Name, x.State.ToString())).SingleOrDefaultAsync(cancellationToken);

    public Task<TenantTaskView?> FindTaskAsync(Guid organizationId, Guid taskId, CancellationToken cancellationToken) =>
        db.Tasks.AsNoTracking().Where(x => x.OrganizationId == organizationId && x.Id == taskId)
            .Select(x => new TenantTaskView(x.Id, x.ProjectId, x.AssigneeMembershipId, x.State)).SingleOrDefaultAsync(cancellationToken);

    public Task<TenantCommentView?> FindCommentAsync(Guid organizationId, Guid commentId, CancellationToken cancellationToken) =>
        db.Comments.AsNoTracking().Where(x => x.OrganizationId == organizationId && x.Id == commentId)
            .Select(x => new TenantCommentView(x.Id, x.TaskId, x.AuthorMembershipId, x.Body)).SingleOrDefaultAsync(cancellationToken);

    public async Task<bool> ChangeTaskStateAsync(Guid organizationId, Guid taskId, TaskState state, CancellationToken cancellationToken)
    {
        var task = await db.Tasks.SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.Id == taskId, cancellationToken);
        if (task is null || !await IsProjectActiveAsync(organizationId, task.ProjectId, cancellationToken)) return false;
        task.ChangeState(state);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> AssignTaskAsync(Guid organizationId, Guid taskId, Guid assigneeMembershipId, CancellationToken cancellationToken)
    {
        var task = await db.Tasks.SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.Id == taskId, cancellationToken);
        if (task is null || !await IsProjectActiveAsync(organizationId, task.ProjectId, cancellationToken)) return false;
        task.AssignTo(assigneeMembershipId);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<Guid?> CreateCommentAsync(Guid organizationId, Guid taskId, Guid authorMembershipId, string body, CancellationToken cancellationToken)
    {
        var task = await db.Tasks.AsNoTracking().SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.Id == taskId, cancellationToken);
        if (task is null || !await IsProjectActiveAsync(organizationId, task.ProjectId, cancellationToken)) return null;
        var comment = new Comment(organizationId, taskId, authorMembershipId, body, DateTimeOffset.UtcNow);
        db.Comments.Add(comment);
        await db.SaveChangesAsync(cancellationToken);
        return comment.Id;
    }

    public async Task<bool> ArchiveProjectAsync(Guid organizationId, Guid projectId, CancellationToken cancellationToken)
    {
        var project = await db.Projects.SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.Id == projectId, cancellationToken);
        if (project is null) return false;
        project.Archive();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private Task<bool> IsProjectActiveAsync(Guid organizationId, Guid projectId, CancellationToken cancellationToken) =>
        db.Projects.AnyAsync(x => x.OrganizationId == organizationId && x.Id == projectId && x.State == ProjectState.Active, cancellationToken);
}

public sealed class EfAuditWriter(ValidationDbContext db) : IAuditWriter
{
    public async Task WriteMembershipRevokedAsync(Guid organizationId, Guid actorMembershipId, Guid subjectMembershipId, CancellationToken cancellationToken)
    {
        db.AuditRecords.Add(new AuditRecord(organizationId, actorMembershipId, subjectMembershipId, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task WriteOwnerTransferredAsync(Guid organizationId, Guid oldOwnerMembershipId, Guid newOwnerMembershipId, CancellationToken cancellationToken)
    {
        db.AuditRecords.Add(new AuditRecord(organizationId, oldOwnerMembershipId, newOwnerMembershipId, DateTimeOffset.UtcNow, "OwnerTransferred"));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task WriteMembershipRoleChangedAsync(Guid organizationId, Guid actorMembershipId, Guid subjectMembershipId, CancellationToken cancellationToken)
    {
        db.AuditRecords.Add(new AuditRecord(organizationId, actorMembershipId, subjectMembershipId, DateTimeOffset.UtcNow, "MembershipRoleChanged"));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task WriteGlobalSecurityAsync(Guid actorUserId, string action, CancellationToken cancellationToken)
    {
        db.AuditRecords.Add(AuditRecord.GlobalSecurity(actorUserId, DateTimeOffset.UtcNow, action));
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class EfAuditReader(ValidationDbContext db) : IAuditReader
{
    public async Task<IReadOnlyList<AuditEntry>> GetTenantRecordsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.AuditRecords.AsNoTracking().Where(x => x.Scope == AuditScope.Tenant && x.OrganizationId == organizationId)
            .OrderBy(x => x.OccurredAt)
            .Select(x => new AuditEntry(x.Id, x.Scope.ToString(), x.OrganizationId, x.ActorMembershipId, x.ActorUserId, x.Action))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AuditEntry>> GetGlobalSecurityRecordsAsync(CancellationToken cancellationToken) =>
        await db.AuditRecords.AsNoTracking().Where(x => x.Scope == AuditScope.GlobalSecurity && x.OrganizationId == null)
            .OrderBy(x => x.OccurredAt)
            .Select(x => new AuditEntry(x.Id, x.Scope.ToString(), x.OrganizationId, x.ActorMembershipId, x.ActorUserId, x.Action))
            .ToListAsync(cancellationToken);
}

public sealed class EfOutboxWriter(ValidationDbContext db) : IOutboxWriter
{
    public async Task AppendMembershipRevokedAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        db.OutboxMessages.Add(new OutboxMessage(organizationId, membershipId, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task AppendOwnerTransferredAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        db.OutboxMessages.Add(new OutboxMessage(organizationId, membershipId, DateTimeOffset.UtcNow, "OwnerTransferred"));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task AppendInvitationAcceptedAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        db.OutboxMessages.Add(new OutboxMessage(organizationId, membershipId, DateTimeOffset.UtcNow, "InvitationAccepted"));
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task AppendMembershipRoleChangedAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        db.OutboxMessages.Add(new OutboxMessage(organizationId, membershipId, DateTimeOffset.UtcNow, "MembershipRoleChanged"));
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class EfOutboxStore(ValidationDbContext db) : IOutboxStore
{
    public async Task<IReadOnlyList<OutboxClaim>> ClaimDueAsync(int batchSize, DateTimeOffset now, TimeSpan lease,
        int maximumAttempts, CancellationToken cancellationToken)
    {
        if (batchSize <= 0 || maximumAttempts <= 0 || lease <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(batchSize));
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = (NpgsqlTransaction)tx.GetDbTransaction();
        command.CommandText = """
            UPDATE "OutboxMessages"
            SET "Status" = 'Failed', "ClaimToken" = NULL, "LockedUntil" = NULL,
                "LastError" = COALESCE("LastError", 'Lease expired after maximum attempts')
            WHERE "Status" = 'Processing' AND "LockedUntil" <= @now AND "AttemptCount" >= @maximumAttempts;
            """;
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("maximumAttempts", maximumAttempts);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await command.DisposeAsync();

        await using var claimCommand = connection.CreateCommand();
        claimCommand.Transaction = (NpgsqlTransaction)tx.GetDbTransaction();
        claimCommand.CommandText = """
            WITH candidates AS (
                SELECT "Id" FROM "OutboxMessages"
                WHERE (("Status" = 'Pending' AND "NextAttemptAt" <= @now)
                    OR ("Status" = 'Processing' AND "LockedUntil" <= @now AND "AttemptCount" < @maximumAttempts))
                ORDER BY "NextAttemptAt", "OccurredAt", "Id"
                LIMIT @batchSize
                FOR UPDATE SKIP LOCKED
            )
            UPDATE "OutboxMessages" AS message
            SET "Status" = 'Processing', "ClaimToken" = gen_random_uuid(),
                "LockedUntil" = @lockedUntil, "AttemptCount" = message."AttemptCount" + 1
            FROM candidates
            WHERE message."Id" = candidates."Id"
            RETURNING message."Id", message."OrganizationId", message."MembershipId", message."EventType",
                message."ClaimToken", message."AttemptCount", message."LockedUntil";
            """;
        claimCommand.Parameters.AddWithValue("now", now);
        claimCommand.Parameters.AddWithValue("maximumAttempts", maximumAttempts);
        claimCommand.Parameters.AddWithValue("batchSize", batchSize);
        claimCommand.Parameters.AddWithValue("lockedUntil", now.Add(lease));
        var claims = new List<OutboxClaim>();
        await using (var reader = await claimCommand.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                claims.Add(new OutboxClaim(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3),
                    reader.GetGuid(4), reader.GetInt32(5), reader.GetFieldValue<DateTimeOffset>(6)));
        }
        await tx.CommitAsync(cancellationToken);
        return claims;
    }

    public async Task<bool> CompleteAsync(Guid eventId, Guid claimToken, CancellationToken cancellationToken) =>
        await db.OutboxMessages.Where(x => x.Id == eventId && x.Status == OutboxStatus.Processing && x.ClaimToken == claimToken)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, OutboxStatus.Completed)
                .SetProperty(x => x.ClaimToken, (Guid?)null).SetProperty(x => x.LockedUntil, (DateTimeOffset?)null), cancellationToken) == 1;

    public async Task<bool> FailAsync(OutboxClaim claim, DateTimeOffset now, TimeSpan baseBackoff, int maximumAttempts,
        string error, CancellationToken cancellationToken)
    {
        var terminal = claim.AttemptCount >= maximumAttempts;
        var multiplier = Math.Pow(2, Math.Min(claim.AttemptCount - 1, 20));
        var retryAt = now.Add(TimeSpan.FromMilliseconds(Math.Min(baseBackoff.TotalMilliseconds * multiplier, TimeSpan.FromHours(1).TotalMilliseconds)));
        var message = error.Length <= 1000 ? error : error[..1000];
        return await db.OutboxMessages.Where(x => x.Id == claim.EventId && x.Status == OutboxStatus.Processing && x.ClaimToken == claim.ClaimToken)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, terminal ? OutboxStatus.Failed : OutboxStatus.Pending)
                .SetProperty(x => x.NextAttemptAt, retryAt)
                .SetProperty(x => x.LastError, message)
                .SetProperty(x => x.ClaimToken, (Guid?)null).SetProperty(x => x.LockedUntil, (DateTimeOffset?)null), cancellationToken) == 1;
    }
}

public sealed class EfIdempotentOutboxConsumer(ValidationDbContext db) : IIdempotentOutboxConsumer
{
    public async Task<bool> HandleAsync(OutboxClaim message, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"ProcessedOutboxEvents\" (\"EventId\",\"ProcessedAt\") VALUES ({message.EventId},{DateTimeOffset.UtcNow}) ON CONFLICT (\"EventId\") DO NOTHING", cancellationToken);
        if (inserted == 1)
        {
            db.ConsumerEffects.Add(new ConsumerEffect(message.EventId, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(cancellationToken);
        }
        await tx.CommitAsync(cancellationToken);
        return inserted == 1;
    }
}

// Spike adapter: owns the EF transaction but exposes only a neutral callback contract to orchestration.
public sealed class EfTransactionCoordinator(ValidationDbContext db) : ITransactionCoordinator
{
    public async Task ExecuteAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await work(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
