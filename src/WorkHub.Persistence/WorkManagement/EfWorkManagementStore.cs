using Microsoft.EntityFrameworkCore;
using WorkHub.Organization.Domain;
using WorkHub.WorkManagement.Application;
using WorkHub.WorkManagement.Domain;
using OrganizationAggregate = WorkHub.Organization.Domain.Organization;
using ProjectAggregate = WorkHub.WorkManagement.Domain.Project;
using TaskAggregate = WorkHub.WorkManagement.Domain.TaskItem;
using WorkTaskStatus = WorkHub.WorkManagement.Domain.TaskStatus;

namespace WorkHub.Persistence.WorkManagement;

internal sealed class EfWorkManagementStore(WorkHubDbContext db) : IWorkManagementStore
{
    public async Task<ProjectView> CreateProjectAsync(ProjectAggregate project, Guid actorMembershipId, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockOrganizationAsync(project.OrganizationId, cancellationToken)) throw new KeyNotFoundException();
        var actor = await LockMembershipAsync(project.OrganizationId, actorMembershipId, cancellationToken);
        if (actor is null || actor.Status != MembershipStatus.Active || actor.Role is not (OrganizationRole.Owner or OrganizationRole.Admin))
            throw new UnauthorizedAccessException();
        db.Add(project);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return ToView(project);
    }

    public async Task<IReadOnlyList<ProjectView>> GetProjectsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.Set<ProjectAggregate>().AsNoTracking().Where(project => project.OrganizationId == organizationId)
            .OrderBy(project => project.Name).Select(project => new ProjectView(project.Id, project.OrganizationId,
                project.Name.Value, project.Description, project.Status.ToString(), project.CreatedAtUtc, project.UpdatedAtUtc))
            .ToListAsync(cancellationToken);

    public Task<ProjectView?> GetProjectDetailsAsync(Guid organizationId, Guid projectId, CancellationToken cancellationToken) =>
        db.Set<ProjectAggregate>().AsNoTracking().Where(project => project.OrganizationId == organizationId && project.Id == projectId)
            .Select(project => new ProjectView(project.Id, project.OrganizationId, project.Name.Value, project.Description,
                project.Status.ToString(), project.CreatedAtUtc, project.UpdatedAtUtc)).SingleOrDefaultAsync(cancellationToken);

    public async Task<TaskView?> CreateTaskAsync(TaskAggregate task, Guid actorMembershipId, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockOrganizationAsync(task.OrganizationId, cancellationToken)) return null;
        var membershipIds = new[] { actorMembershipId, task.AssigneeMembershipId }.Where(id => id.HasValue).Select(id => id!.Value).Distinct().Order().ToArray();
        var locked = new Dictionary<Guid, Membership>();
        foreach (var id in membershipIds)
        {
            var membership = await LockMembershipAsync(task.OrganizationId, id, cancellationToken);
            if (membership is not null) locked[id] = membership;
        }
        if (!locked.TryGetValue(actorMembershipId, out var actor) || actor.Status != MembershipStatus.Active)
            throw new UnauthorizedAccessException();
        if (task.AssigneeMembershipId is { } assigneeId
            && (!locked.TryGetValue(assigneeId, out var assignee) || assignee.Status != MembershipStatus.Active))
            throw new InvalidOperationException("Assignee must be an active member of this organization.");
        var project = await db.Set<ProjectAggregate>().SingleOrDefaultAsync(project =>
            project.OrganizationId == task.OrganizationId && project.Id == task.ProjectId, cancellationToken);
        if (project is null) return null;
        if (project.Status != ProjectStatus.Active) throw new InvalidOperationException("Archived projects are read-only.");
        db.Add(task);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return await GetTaskDetailsAsync(task.OrganizationId, task.ProjectId, task.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<TaskView>> GetTasksAsync(Guid organizationId, Guid projectId, CancellationToken cancellationToken) =>
        await TaskQuery(db.Set<TaskAggregate>().AsNoTracking()
                .Where(task => task.OrganizationId == organizationId && task.ProjectId == projectId))
            .ToListAsync(cancellationToken);

    public Task<TaskView?> GetTaskDetailsAsync(Guid organizationId, Guid projectId, Guid taskId, CancellationToken cancellationToken) =>
        TaskQuery(db.Set<TaskAggregate>().AsNoTracking()
                .Where(task => task.OrganizationId == organizationId && task.ProjectId == projectId && task.Id == taskId))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<bool> UpdateTaskAsync(Guid organizationId, Guid projectId, Guid taskId, Guid actorMembershipId,
        UpdateTaskCommand command, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var task = await LockWritableTaskAsync(organizationId, projectId, taskId, actorMembershipId, cancellationToken);
        if (task is null || task.Version != command.Version) return false;
        task.Update(command.Title, command.Description, Enum.Parse<TaskPriority>(command.Priority!, true), DateTime.UtcNow);
        return await SaveTaskAsync(cancellationToken);
    }

    public async Task<bool> UpdateTaskStatusAsync(Guid organizationId, Guid projectId, Guid taskId, Guid actorMembershipId,
        WorkTaskStatus status, long version, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var task = await LockWritableTaskAsync(organizationId, projectId, taskId, actorMembershipId, cancellationToken);
        if (task is null || task.Version != version) return false;
        task.ChangeStatus(status, DateTime.UtcNow);
        return await SaveTaskAsync(cancellationToken);
    }

    public async Task<bool> AssignTaskAsync(Guid organizationId, Guid projectId, Guid taskId, Guid actorMembershipId,
        Guid? assigneeMembershipId, long version, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockOrganizationAsync(organizationId, cancellationToken)) return false;
        var ids = new[] { actorMembershipId, assigneeMembershipId }.Where(id => id.HasValue).Select(id => id!.Value).Distinct().Order().ToArray();
        var locked = new Dictionary<Guid, Membership>();
        foreach (var id in ids)
        {
            var membership = await LockMembershipAsync(organizationId, id, cancellationToken);
            if (membership is not null) locked[id] = membership;
        }
        if (!locked.TryGetValue(actorMembershipId, out var actor) || actor.Status != MembershipStatus.Active)
            throw new UnauthorizedAccessException();
        if (assigneeMembershipId is { } assigneeId
            && (!locked.TryGetValue(assigneeId, out var assignee) || assignee.Status != MembershipStatus.Active))
            throw new InvalidOperationException("Assignee must be an active member of this organization.");
        var project = await db.Set<ProjectAggregate>().SingleOrDefaultAsync(p => p.OrganizationId == organizationId && p.Id == projectId, cancellationToken);
        if (project is null || project.Status != ProjectStatus.Active) return false;
        var task = await db.Set<TaskAggregate>().SingleOrDefaultAsync(t => t.OrganizationId == organizationId && t.ProjectId == projectId && t.Id == taskId, cancellationToken);
        if (task is null || task.Version != version) return false;
        if (assigneeMembershipId is { } assignId) task.Assign(assignId, DateTime.UtcNow); else task.Unassign(DateTime.UtcNow);
        return await SaveTaskAsync(cancellationToken);
    }

    private async Task<TaskAggregate?> LockWritableTaskAsync(Guid organizationId, Guid projectId, Guid taskId,
        Guid actorMembershipId, CancellationToken cancellationToken)
    {
        if (!await LockOrganizationAsync(organizationId, cancellationToken)) return null;
        var actor = await LockMembershipAsync(organizationId, actorMembershipId, cancellationToken);
        if (actor is null || actor.Status != MembershipStatus.Active) throw new UnauthorizedAccessException();
        var project = await db.Set<ProjectAggregate>().SingleOrDefaultAsync(p => p.OrganizationId == organizationId && p.Id == projectId, cancellationToken);
        if (project is null || project.Status != ProjectStatus.Active) return null;
        return await db.Set<TaskAggregate>().SingleOrDefaultAsync(t => t.OrganizationId == organizationId && t.ProjectId == projectId && t.Id == taskId, cancellationToken);
    }

    private async Task<bool> SaveTaskAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await db.Database.CommitTransactionAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            await db.Database.RollbackTransactionAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return false;
        }
        catch
        {
            await db.Database.RollbackTransactionAsync(cancellationToken);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<bool> LockOrganizationAsync(Guid organizationId, CancellationToken ct) =>
        await db.Set<OrganizationAggregate>().FromSqlInterpolated($"SELECT * FROM organizations WHERE id = {organizationId} FOR UPDATE")
            .AsNoTracking().FirstOrDefaultAsync(ct) is not null;

    private Task<Membership?> LockMembershipAsync(Guid organizationId, Guid membershipId, CancellationToken ct) =>
        db.Set<Membership>().FromSqlInterpolated($"SELECT * FROM memberships WHERE organization_id = {organizationId} AND id = {membershipId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

    private IQueryable<TaskView> TaskQuery(IQueryable<TaskAggregate> tasks) =>
        from task in tasks
        join project in db.Set<ProjectAggregate>().AsNoTracking()
            on new { task.OrganizationId, task.ProjectId } equals new { project.OrganizationId, ProjectId = project.Id }
        select new TaskView(task.Id, task.OrganizationId, task.ProjectId, task.Title.Value, task.Description,
            task.Status.ToString(), task.Priority.ToString(), task.CreatedAtUtc, task.UpdatedAtUtc,
            task.CreatedByUserId,
            task.AssigneeMembershipId == null ? null : db.Set<Membership>().Where(m =>
                m.OrganizationId == task.OrganizationId && m.Id == task.AssigneeMembershipId).Select(m => (Guid?)m.UserId).FirstOrDefault(),
            task.Version);

    private static ProjectView ToView(ProjectAggregate project) =>
        new(project.Id, project.OrganizationId, project.Name.Value, project.Description, project.Status.ToString(), project.CreatedAtUtc, project.UpdatedAtUtc);
}
