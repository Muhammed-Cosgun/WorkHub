using Validation.Domain;
using Validation.Modules.Organization;
using Validation.Modules.WorkManagement;

namespace Validation.Orchestration;

// The caller supplies a tenant and membership identity in this spike. A real host must derive UserId
// from its authenticated principal and resolve the matching Membership server-side.
public sealed record TenantActorContext(Guid OrganizationId, Guid ActorMembershipId);

public sealed class TenantResourceNotFoundException() : InvalidOperationException("The requested tenant resource was not found.");

public sealed class TenantWorkManagement(
    ITransactionCoordinator transactions,
    IMembershipStore memberships,
    ITenantWorkStore work)
{
    public async Task<TenantProjectView> GetProjectAsync(TenantActorContext actor, Guid projectId, CancellationToken ct = default)
    {
        await RequireActiveMemberAsync(actor, ct);
        return await work.FindProjectAsync(actor.OrganizationId, projectId, ct) ?? throw new TenantResourceNotFoundException();
    }

    public async Task<TenantTaskView> GetTaskAsync(TenantActorContext actor, Guid taskId, CancellationToken ct = default)
    {
        await RequireActiveMemberAsync(actor, ct);
        return await work.FindTaskAsync(actor.OrganizationId, taskId, ct) ?? throw new TenantResourceNotFoundException();
    }

    public async Task<TenantCommentView> GetCommentAsync(TenantActorContext actor, Guid commentId, CancellationToken ct = default)
    {
        await RequireActiveMemberAsync(actor, ct);
        return await work.FindCommentAsync(actor.OrganizationId, commentId, ct) ?? throw new TenantResourceNotFoundException();
    }

    public Task ChangeTaskStateAsync(TenantActorContext actor, Guid taskId, TaskState state, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async tx =>
        {
            await LockActiveAsync(actor.OrganizationId, actor.ActorMembershipId, tx);
            if (!await work.ChangeTaskStateAsync(actor.OrganizationId, taskId, state, tx)) throw new TenantResourceNotFoundException();
        }, ct);

    public Task AssignTaskAsync(TenantActorContext actor, Guid taskId, Guid assigneeMembershipId, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async tx =>
        {
            foreach (var id in new[] { actor.ActorMembershipId, assigneeMembershipId }.Distinct().OrderBy(x => x))
                await LockActiveAsync(actor.OrganizationId, id, tx);
            if (!await work.AssignTaskAsync(actor.OrganizationId, taskId, assigneeMembershipId, tx)) throw new TenantResourceNotFoundException();
        }, ct);

    public async Task<Guid> CreateCommentAsync(TenantActorContext actor, Guid taskId, string body, CancellationToken ct = default)
    {
        Guid? id = null;
        await transactions.ExecuteAsync(async tx =>
        {
            await LockActiveAsync(actor.OrganizationId, actor.ActorMembershipId, tx);
            id = await work.CreateCommentAsync(actor.OrganizationId, taskId, actor.ActorMembershipId, body, tx);
            if (id is null) throw new TenantResourceNotFoundException();
        }, ct);
        return id!.Value;
    }

    public Task ArchiveProjectAsync(TenantActorContext actor, Guid projectId, CancellationToken ct = default) =>
        transactions.ExecuteAsync(async tx =>
        {
            await memberships.LockOrganizationAsync(actor.OrganizationId, tx);
            var member = await LockActiveAsync(actor.OrganizationId, actor.ActorMembershipId, tx);
            if (member.Role is not ("Owner" or "Admin")) throw new InvalidOperationException("Only Owner or Admin can archive a project.");
            if (!await work.ArchiveProjectAsync(actor.OrganizationId, projectId, tx)) throw new TenantResourceNotFoundException();
        }, ct);

    private async Task RequireActiveMemberAsync(TenantActorContext actor, CancellationToken ct)
    {
        if (actor.OrganizationId == Guid.Empty || actor.ActorMembershipId == Guid.Empty) throw new TenantResourceNotFoundException();
        var member = await memberships.FindMembershipAsync(actor.OrganizationId, actor.ActorMembershipId, ct);
        if (member is null || member.State != MembershipState.Active.ToString()) throw new TenantResourceNotFoundException();
    }

    private async Task<LockedMembership> LockActiveAsync(Guid organizationId, Guid membershipId, CancellationToken ct)
    {
        if (organizationId == Guid.Empty || membershipId == Guid.Empty) throw new TenantResourceNotFoundException();
        var member = await memberships.LockMembershipAsync(organizationId, membershipId, ct);
        if (member is null || member.State != MembershipState.Active.ToString()) throw new TenantResourceNotFoundException();
        return member;
    }
}
