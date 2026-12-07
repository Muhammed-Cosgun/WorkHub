using Validation.Modules.Audit;
using Validation.Modules.Organization;
using Validation.Modules.Outbox;
using Validation.Modules.WorkManagement;

namespace Validation.Orchestration;

public interface ITransactionCoordinator
{
    Task ExecuteAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken);
}

// Test-only seam for deterministic rollback experiments; not a production application pattern.
public enum RevokeStage { TaskAssignmentsCleared, MembershipRevoked, AuditWritten }
public interface IFailureInjector { void At(RevokeStage stage); }
public sealed class NoFailureInjector : IFailureInjector { public void At(RevokeStage stage) { } }

// Spike-only synchronization seam used by PostgreSQL concurrency tests.
public enum MembershipWorkflowKind { Assignment, Revoke, OwnerTransfer, InvitationAcceptance, CreateInvitation, ChangeRole }
public interface IMembershipWorkflowTestBarrier
{
    Task AfterMembershipLockedAsync(MembershipWorkflowKind workflow, CancellationToken cancellationToken);
    Task AfterOrganizationLockedAsync(MembershipWorkflowKind workflow, CancellationToken cancellationToken) => Task.CompletedTask;
    Task AfterInvitationMembershipReadyAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    Task AfterInvitationAuthorizedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    Task AfterMembershipRoleChangedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
public sealed class NoMembershipWorkflowTestBarrier : IMembershipWorkflowTestBarrier
{
    public Task AfterMembershipLockedAsync(MembershipWorkflowKind workflow, CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class RevokeMembershipWorkflow(
    ITransactionCoordinator transaction,
    IMembershipStore memberships,
    ITaskAssignmentStore tasks,
    IAuditWriter audit,
    IOutboxWriter outbox,
    IFailureInjector failureInjector,
    IMembershipWorkflowTestBarrier concurrencyBarrier)
{
    public Task ExecuteAsync(Guid organizationId, Guid actorMembershipId, Guid targetMembershipId, CancellationToken cancellationToken = default) =>
        transaction.ExecuteAsync(async ct =>
        {
            // Global lifecycle lock order: Organization, then Membership.
            await memberships.LockOrganizationAsync(organizationId, ct);
            var target = await memberships.LockMembershipAsync(organizationId, targetMembershipId, ct)
                ?? throw new InvalidOperationException("Membership not found.");
            if (target.State != "Active") throw new InvalidOperationException("Membership is not active.");
            if (target.Role == "Owner") throw new InvalidOperationException("Owner must transfer ownership before leaving.");
            await concurrencyBarrier.AfterMembershipLockedAsync(MembershipWorkflowKind.Revoke, ct);

            await tasks.ClearOpenAssignmentsAsync(organizationId, targetMembershipId, ct);
            failureInjector.At(RevokeStage.TaskAssignmentsCleared);
            await memberships.RevokeAsync(organizationId, targetMembershipId, ct);
            failureInjector.At(RevokeStage.MembershipRevoked);
            await audit.WriteMembershipRevokedAsync(organizationId, actorMembershipId, targetMembershipId, ct);
            failureInjector.At(RevokeStage.AuditWritten);
            await outbox.AppendMembershipRevokedAsync(organizationId, targetMembershipId, ct);
        }, cancellationToken);
}

public sealed class AssignTaskWorkflow(
    ITransactionCoordinator transaction,
    IMembershipStore memberships,
    ITaskAssignmentStore tasks,
    IMembershipWorkflowTestBarrier concurrencyBarrier)
{
    public Task ExecuteAsync(Guid organizationId, Guid taskId, Guid assigneeMembershipId, CancellationToken cancellationToken = default) =>
        transaction.ExecuteAsync(async ct =>
        {
            // Assignment follows Membership → Task ordering and deliberately does not lock Organization.
            var assignee = await memberships.LockMembershipAsync(organizationId, assigneeMembershipId, ct)
                ?? throw new InvalidOperationException("Membership not found.");
            if (assignee.State != "Active") throw new InvalidOperationException("Membership is not active.");
            await concurrencyBarrier.AfterMembershipLockedAsync(MembershipWorkflowKind.Assignment, ct);
            await tasks.AssignAsync(organizationId, taskId, assigneeMembershipId, ct);
        }, cancellationToken);
}

public sealed class OwnerTransferWorkflow(
    ITransactionCoordinator transaction,
    IMembershipStore memberships,
    IAuditWriter audit,
    IOutboxWriter outbox,
    IMembershipWorkflowTestBarrier testBarrier)
{
    public Task ExecuteAsync(Guid organizationId, Guid actorMembershipId, Guid targetMembershipId, CancellationToken cancellationToken = default) =>
        transaction.ExecuteAsync(async ct =>
        {
            await memberships.LockOrganizationAsync(organizationId, ct);
            await testBarrier.AfterOrganizationLockedAsync(MembershipWorkflowKind.OwnerTransfer, ct);

            // Preserve the agreed order: Organization, then Membership rows in stable ID order.
            foreach (var membershipId in new[] { actorMembershipId, targetMembershipId }.OrderBy(x => x))
            {
                var member = await memberships.LockMembershipAsync(organizationId, membershipId, ct)
                    ?? throw new InvalidOperationException("Membership not found.");
                if (member.State != "Active") throw new InvalidOperationException("Membership is not active.");
                if (membershipId == actorMembershipId && member.Role != "Owner")
                    throw new InvalidOperationException("Only the current Owner can transfer ownership.");
                if (membershipId == targetMembershipId && targetMembershipId == actorMembershipId)
                    throw new InvalidOperationException("Owner transfer target must be a different member.");
            }

            await memberships.TransferOwnerRolesAsync(organizationId, actorMembershipId, targetMembershipId, ct);
            await audit.WriteOwnerTransferredAsync(organizationId, actorMembershipId, targetMembershipId, ct);
            await outbox.AppendOwnerTransferredAsync(organizationId, targetMembershipId, ct);
        }, cancellationToken);
}

public sealed record InvitationAcceptanceResult(Guid MembershipId, bool AlreadyAccepted);

public sealed class AcceptInvitationWorkflow(
    ITransactionCoordinator transaction,
    IMembershipStore memberships,
    IInvitationStore invitations,
    IOutboxWriter outbox,
    IMembershipWorkflowTestBarrier testBarrier)
{
    public async Task<InvitationAcceptanceResult> ExecuteAsync(Guid organizationId, Guid invitationId, Guid userId, string verifiedEmail, CancellationToken cancellationToken = default)
    {
        InvitationAcceptanceResult? result = null;
        await transaction.ExecuteAsync(async ct =>
        {
            await memberships.LockOrganizationAsync(organizationId, ct);
            var invitation = await invitations.LockInvitationAsync(organizationId, invitationId, ct)
                ?? throw new InvalidOperationException("Invitation not found.");

            if (invitation.State == "Accepted")
            {
                if (invitation.AcceptedByUserId != userId || invitation.AcceptedMembershipId is null)
                    throw new InvalidOperationException("Invitation has already been accepted by another user.");
                result = new InvitationAcceptanceResult(invitation.AcceptedMembershipId.Value, AlreadyAccepted: true);
                return;
            }
            if (!string.Equals(invitation.InvitedEmail.Trim(), verifiedEmail.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Verified email does not match the invitation.");

            var existing = await memberships.LockMembershipByUserAsync(organizationId, userId, ct);
            Guid membershipId;
            if (existing is null)
            {
                membershipId = await memberships.CreateMembershipAsync(organizationId, userId, ct);
            }
            else
            {
                membershipId = existing.MembershipId;
                if (existing.State == "Revoked")
                    await memberships.ReactivateMembershipAsMemberAsync(organizationId, membershipId, ct);
            }

            await testBarrier.AfterInvitationMembershipReadyAsync(ct);
            await invitations.MarkAcceptedAsync(organizationId, invitationId, userId, membershipId, ct);
            await outbox.AppendInvitationAcceptedAsync(organizationId, membershipId, ct);
            result = new InvitationAcceptanceResult(membershipId, AlreadyAccepted: false);
        }, cancellationToken);

        return result ?? throw new InvalidOperationException("Invitation acceptance did not produce a result.");
    }
}

public sealed class CreateInvitationWorkflow(
    ITransactionCoordinator transaction,
    IMembershipStore memberships,
    IInvitationStore invitations,
    IMembershipWorkflowTestBarrier testBarrier)
{
    public async Task<Guid> ExecuteAsync(Guid organizationId, Guid actorMembershipId, string invitedEmail,
        RequestedInvitationRole requestedRole, CancellationToken cancellationToken = default)
    {
        Guid? invitationId = null;
        await transaction.ExecuteAsync(async ct =>
        {
            // Invitation and role-change workflows share Organization → Membership lock ordering.
            await memberships.LockOrganizationAsync(organizationId, ct);
            var actor = await memberships.LockMembershipAsync(organizationId, actorMembershipId, ct)
                ?? throw new InvalidOperationException("Actor is not a member of this organization.");
            if (actor.State != "Active") throw new InvalidOperationException("Only an active member can invite.");

            var permitted = actor.Role switch
            {
                "Owner" => true,
                "Admin" => requestedRole == RequestedInvitationRole.Member,
                _ => false
            };
            if (!permitted) throw new InvalidOperationException("Actor is not allowed to create this invitation.");

            await testBarrier.AfterInvitationAuthorizedAsync(ct);
            invitationId = await invitations.CreatePendingAsync(organizationId, invitedEmail, ct);
        }, cancellationToken);
        return invitationId ?? throw new InvalidOperationException("Invitation was not created.");
    }
}

public sealed class ChangeAdminToMemberWorkflow(
    ITransactionCoordinator transaction,
    IMembershipStore memberships,
    IAuditWriter audit,
    IOutboxWriter outbox,
    IMembershipWorkflowTestBarrier testBarrier)
{
    public Task ExecuteAsync(Guid organizationId, Guid ownerMembershipId, Guid adminMembershipId, CancellationToken cancellationToken = default) =>
        transaction.ExecuteAsync(async ct =>
        {
            await memberships.LockOrganizationAsync(organizationId, ct);
            var locked = new Dictionary<Guid, LockedMembership>();
            foreach (var membershipId in new[] { ownerMembershipId, adminMembershipId }.OrderBy(x => x))
            {
                var member = await memberships.LockMembershipAsync(organizationId, membershipId, ct)
                    ?? throw new InvalidOperationException("Membership not found in this organization.");
                locked.Add(membershipId, member);
            }

            var actor = locked[ownerMembershipId];
            var target = locked[adminMembershipId];
            if (actor.State != "Active" || actor.Role != "Owner")
                throw new InvalidOperationException("Only the active Owner can change an Admin role.");
            if (target.State != "Active" || target.Role != "Admin")
                throw new InvalidOperationException("Target must be an active Admin.");

            await memberships.ChangeAdminToMemberAsync(organizationId, adminMembershipId, ct);
            await audit.WriteMembershipRoleChangedAsync(organizationId, ownerMembershipId, adminMembershipId, ct);
            await outbox.AppendMembershipRoleChangedAsync(organizationId, adminMembershipId, ct);
            await testBarrier.AfterMembershipRoleChangedAsync(ct);
        }, cancellationToken);
}
