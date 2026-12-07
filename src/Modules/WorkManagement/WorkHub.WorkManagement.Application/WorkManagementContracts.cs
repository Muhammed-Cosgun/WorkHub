using WorkHub.Organization.Application;
using WorkHub.WorkManagement.Domain;
using WorkTaskStatus = WorkHub.WorkManagement.Domain.TaskStatus;

namespace WorkHub.WorkManagement.Application;

public sealed record ProjectView(Guid ProjectId, Guid OrganizationId, string Name, string? Description,
    string Status, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
public sealed record TaskView(Guid TaskId, Guid OrganizationId, Guid ProjectId, string Title, string? Description,
    string Status, string Priority, DateTime CreatedAtUtc, DateTime UpdatedAtUtc,
    Guid CreatedByUserId, Guid? AssigneeUserId, long Version);
public sealed record WorkManagementResult<T>(T? Value, string? ErrorCode = null, string? Error = null)
{
    public bool Succeeded => ErrorCode is null;
    public static WorkManagementResult<T> Success(T value) => new(value);
    public static WorkManagementResult<T> Failure(string code, string error) => new(default, code, error);
}
public sealed record CreateProjectCommand(string? Name, string? Description);
public sealed record CreateTaskCommand(string? Title, string? Description, string? Priority = null, Guid? AssigneeUserId = null);
public sealed record UpdateTaskCommand(string? Title, string? Description, string? Priority, long Version);

public interface IWorkManagementStore
{
    Task<ProjectView> CreateProjectAsync(Project project, Guid actorMembershipId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ProjectView>> GetProjectsAsync(Guid organizationId, CancellationToken cancellationToken);
    Task<ProjectView?> GetProjectDetailsAsync(Guid organizationId, Guid projectId, CancellationToken cancellationToken);
    Task<TaskView?> CreateTaskAsync(TaskItem task, Guid actorMembershipId, CancellationToken cancellationToken);
    Task<IReadOnlyList<TaskView>> GetTasksAsync(Guid organizationId, Guid projectId, CancellationToken cancellationToken);
    Task<TaskView?> GetTaskDetailsAsync(Guid organizationId, Guid projectId, Guid taskId, CancellationToken cancellationToken);
    Task<bool> UpdateTaskAsync(Guid organizationId, Guid projectId, Guid taskId, Guid actorMembershipId,
        UpdateTaskCommand command, CancellationToken cancellationToken);
    Task<bool> UpdateTaskStatusAsync(Guid organizationId, Guid projectId, Guid taskId, Guid actorMembershipId,
        WorkTaskStatus status, long version, CancellationToken cancellationToken);
    Task<bool> AssignTaskAsync(Guid organizationId, Guid projectId, Guid taskId, Guid actorMembershipId,
        Guid? assigneeMembershipId, long version, CancellationToken cancellationToken);
}

public interface IWorkManagementUseCases
{
    Task<WorkManagementResult<ProjectView>> CreateProjectAsync(Guid organizationId, Guid userId, CreateProjectCommand command, CancellationToken cancellationToken);
    Task<WorkManagementResult<IReadOnlyList<ProjectView>>> GetProjectsAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);
    Task<WorkManagementResult<ProjectView>> GetProjectDetailsAsync(Guid organizationId, Guid projectId, Guid userId, CancellationToken cancellationToken);
    Task<WorkManagementResult<TaskView>> CreateTaskAsync(Guid organizationId, Guid projectId, Guid userId, CreateTaskCommand command, CancellationToken cancellationToken);
    Task<WorkManagementResult<IReadOnlyList<TaskView>>> GetTasksAsync(Guid organizationId, Guid projectId, Guid userId, CancellationToken cancellationToken);
    Task<WorkManagementResult<TaskView>> GetTaskDetailsAsync(Guid organizationId, Guid projectId, Guid taskId, Guid userId, CancellationToken cancellationToken);
    Task<WorkManagementResult<TaskView>> UpdateTaskAsync(Guid organizationId, Guid projectId, Guid taskId, Guid userId, UpdateTaskCommand command, CancellationToken cancellationToken);
    Task<WorkManagementResult<TaskView>> UpdateTaskStatusAsync(Guid organizationId, Guid projectId, Guid taskId, Guid userId, string? status, long version, CancellationToken cancellationToken);
    Task<WorkManagementResult<TaskView>> AssignTaskAsync(Guid organizationId, Guid projectId, Guid taskId, Guid userId, Guid? assigneeUserId, long version, CancellationToken cancellationToken);
}

public sealed class WorkManagementService(
    IWorkManagementStore store,
    IOrganizationMembershipQueries memberships) : IWorkManagementUseCases
{
    public async Task<WorkManagementResult<ProjectView>> CreateProjectAsync(Guid organizationId, Guid userId,
        CreateProjectCommand command, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(organizationId, userId, cancellationToken);
        if (actor is null) return Forbidden<ProjectView>();
        if (actor.Role is not ("Owner" or "Admin")) return Forbidden<ProjectView>();
        if (!ProjectName.TryCreate(command.Name, out var name)) return Invalid<ProjectView>("name", "A project name is required (maximum 150 characters).");
        if (command.Description?.Length > 4000) return Invalid<ProjectView>("description", "Description must be at most 4000 characters.");
        var now = DateTime.UtcNow;
        var project = Project.Create(organizationId, name!, command.Description, now);
        try { return WorkManagementResult<ProjectView>.Success(await store.CreateProjectAsync(project, actor.MembershipId, cancellationToken)); }
        catch (UnauthorizedAccessException) { return Forbidden<ProjectView>(); }
        catch (KeyNotFoundException) { return NotFound<ProjectView>(); }
    }

    public async Task<WorkManagementResult<IReadOnlyList<ProjectView>>> GetProjectsAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        if (await GetActorAsync(organizationId, userId, cancellationToken) is null) return Forbidden<IReadOnlyList<ProjectView>>();
        return WorkManagementResult<IReadOnlyList<ProjectView>>.Success(await store.GetProjectsAsync(organizationId, cancellationToken));
    }

    public async Task<WorkManagementResult<ProjectView>> GetProjectDetailsAsync(Guid organizationId, Guid projectId, Guid userId, CancellationToken cancellationToken)
    {
        if (await GetActorAsync(organizationId, userId, cancellationToken) is null) return Forbidden<ProjectView>();
        var project = await store.GetProjectDetailsAsync(organizationId, projectId, cancellationToken);
        return project is null ? NotFound<ProjectView>() : WorkManagementResult<ProjectView>.Success(project);
    }

    public async Task<WorkManagementResult<TaskView>> CreateTaskAsync(Guid organizationId, Guid projectId, Guid userId,
        CreateTaskCommand command, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(organizationId, userId, cancellationToken);
        if (actor is null) return Forbidden<TaskView>();
        if (!TaskTitle.TryCreate(command.Title, out var title)) return Invalid<TaskView>("title", "A task title is required (maximum 200 characters).");
        if (command.Description?.Length > 10000) return Invalid<TaskView>("description", "Description must be at most 10000 characters.");
        if (!TryPriority(command.Priority, out var priority)) return Invalid<TaskView>("priority", "Priority must be Low, Medium, High, or Urgent.");
        Guid? assigneeMembershipId = null;
        if (command.AssigneeUserId is { } assigneeUserId)
        {
            var assignee = await GetActorAsync(organizationId, assigneeUserId, cancellationToken);
            if (assignee is null) return Invalid<TaskView>("assigneeUserId", "Assignee must be an active member of this organization.");
            assigneeMembershipId = assignee.MembershipId;
        }
        var task = TaskItem.Create(organizationId, projectId, title!, command.Description, userId,
            assigneeMembershipId, priority, DateTime.UtcNow);
        try
        {
            var created = await store.CreateTaskAsync(task, actor.MembershipId, cancellationToken);
            return created is null ? NotFound<TaskView>() : WorkManagementResult<TaskView>.Success(created);
        }
        catch (InvalidOperationException exception) { return Invalid<TaskView>("task", exception.Message); }
        catch (UnauthorizedAccessException) { return Forbidden<TaskView>(); }
    }

    public async Task<WorkManagementResult<IReadOnlyList<TaskView>>> GetTasksAsync(Guid organizationId, Guid projectId, Guid userId, CancellationToken cancellationToken)
    {
        if (await GetActorAsync(organizationId, userId, cancellationToken) is null) return Forbidden<IReadOnlyList<TaskView>>();
        if (await store.GetProjectDetailsAsync(organizationId, projectId, cancellationToken) is null) return NotFound<IReadOnlyList<TaskView>>();
        return WorkManagementResult<IReadOnlyList<TaskView>>.Success(await store.GetTasksAsync(organizationId, projectId, cancellationToken));
    }

    public async Task<WorkManagementResult<TaskView>> GetTaskDetailsAsync(Guid organizationId, Guid projectId, Guid taskId, Guid userId, CancellationToken cancellationToken)
    {
        if (await GetActorAsync(organizationId, userId, cancellationToken) is null) return Forbidden<TaskView>();
        var task = await store.GetTaskDetailsAsync(organizationId, projectId, taskId, cancellationToken);
        return task is null ? NotFound<TaskView>() : WorkManagementResult<TaskView>.Success(task);
    }

    public async Task<WorkManagementResult<TaskView>> UpdateTaskAsync(Guid organizationId, Guid projectId, Guid taskId, Guid userId,
        UpdateTaskCommand command, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(organizationId, userId, cancellationToken);
        if (actor is null) return Forbidden<TaskView>();
        if (!TaskTitle.TryCreate(command.Title, out _)) return Invalid<TaskView>("title", "A task title is required (maximum 200 characters).");
        if (!TryPriority(command.Priority, out var priority)) return Invalid<TaskView>("priority", "Priority must be Low, Medium, High, or Urgent.");
        if (command.Description?.Length > 10000) return Invalid<TaskView>("description", "Description must be at most 10000 characters.");
        try
        {
            var updated = await store.UpdateTaskAsync(organizationId, projectId, taskId, actor.MembershipId, command with { Priority = priority.ToString() }, cancellationToken);
            return updated ? await GetTaskDetailsAsync(organizationId, projectId, taskId, userId, cancellationToken) : await ConflictOrNotFound(organizationId, projectId, taskId, userId, cancellationToken);
        }
        catch (UnauthorizedAccessException) { return Forbidden<TaskView>(); }
    }

    public async Task<WorkManagementResult<TaskView>> UpdateTaskStatusAsync(Guid organizationId, Guid projectId, Guid taskId, Guid userId,
        string? status, long version, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(organizationId, userId, cancellationToken);
        if (actor is null) return Forbidden<TaskView>();
        if (!Enum.TryParse<WorkTaskStatus>(status, true, out var parsed) || !Enum.IsDefined(parsed)) return Invalid<TaskView>("status", "Status must be Todo, InProgress, or Done.");
        try
        {
            var updated = await store.UpdateTaskStatusAsync(organizationId, projectId, taskId, actor.MembershipId, parsed, version, cancellationToken);
            return updated ? await GetTaskDetailsAsync(organizationId, projectId, taskId, userId, cancellationToken) : await ConflictOrNotFound(organizationId, projectId, taskId, userId, cancellationToken);
        }
        catch (UnauthorizedAccessException) { return Forbidden<TaskView>(); }
    }

    public async Task<WorkManagementResult<TaskView>> AssignTaskAsync(Guid organizationId, Guid projectId, Guid taskId, Guid userId,
        Guid? assigneeUserId, long version, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(organizationId, userId, cancellationToken);
        if (actor is null) return Forbidden<TaskView>();
        Guid? assigneeMembershipId = null;
        if (assigneeUserId is { } assigneeId)
        {
            var assignee = await GetActorAsync(organizationId, assigneeId, cancellationToken);
            if (assignee is null) return Invalid<TaskView>("assigneeUserId", "Assignee must be an active member of this organization.");
            assigneeMembershipId = assignee.MembershipId;
        }
        try
        {
            var updated = await store.AssignTaskAsync(organizationId, projectId, taskId, actor.MembershipId, assigneeMembershipId, version, cancellationToken);
            return updated ? await GetTaskDetailsAsync(organizationId, projectId, taskId, userId, cancellationToken) : await ConflictOrNotFound(organizationId, projectId, taskId, userId, cancellationToken);
        }
        catch (InvalidOperationException exception) { return Invalid<TaskView>("assigneeUserId", exception.Message); }
        catch (UnauthorizedAccessException) { return Forbidden<TaskView>(); }
    }

    private Task<ActiveOrganizationMembership?> GetActorAsync(Guid organizationId, Guid userId, CancellationToken ct) =>
        organizationId == Guid.Empty || userId == Guid.Empty
            ? Task.FromResult<ActiveOrganizationMembership?>(null)
            : memberships.FindActiveAsync(organizationId, userId, ct);

    private async Task<WorkManagementResult<TaskView>> ConflictOrNotFound(Guid org, Guid project, Guid task, Guid user, CancellationToken ct) =>
        await store.GetTaskDetailsAsync(org, project, task, ct) is null
            ? NotFound<TaskView>()
            : WorkManagementResult<TaskView>.Failure("conflict", "Task changed concurrently. Reload it and retry.");

    private static bool TryPriority(string? value, out TaskPriority priority)
    {
        if (string.IsNullOrWhiteSpace(value)) { priority = TaskPriority.Medium; return true; }
        return Enum.TryParse(value, true, out priority) && Enum.IsDefined(priority);
    }
    private static WorkManagementResult<T> Forbidden<T>() => WorkManagementResult<T>.Failure("forbidden", "An active organization membership is required.");
    private static WorkManagementResult<T> NotFound<T>() => WorkManagementResult<T>.Failure("notFound", "The requested resource was not found.");
    private static WorkManagementResult<T> Invalid<T>(string key, string error) => WorkManagementResult<T>.Failure("validation", $"{key}: {error}");
}
