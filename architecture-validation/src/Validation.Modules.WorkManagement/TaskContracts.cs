using Validation.Domain;

namespace Validation.Modules.WorkManagement;

public interface ITaskAssignmentStore
{
    Task<int> ClearOpenAssignmentsAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
    Task AssignAsync(Guid organizationId, Guid taskId, Guid membershipId, CancellationToken cancellationToken);
}

public sealed record TenantProjectView(Guid Id, string Name, string State);
public sealed record TenantTaskView(Guid Id, Guid ProjectId, Guid? AssigneeMembershipId, TaskState State);
public sealed record TenantCommentView(Guid Id, Guid TaskId, Guid AuthorMembershipId, string Body);

// Every persistence operation is explicitly tenant-scoped. These contracts return views, never ORM entities.
public interface ITenantWorkStore
{
    Task<TenantProjectView?> FindProjectAsync(Guid organizationId, Guid projectId, CancellationToken cancellationToken);
    Task<TenantTaskView?> FindTaskAsync(Guid organizationId, Guid taskId, CancellationToken cancellationToken);
    Task<TenantCommentView?> FindCommentAsync(Guid organizationId, Guid commentId, CancellationToken cancellationToken);
    Task<bool> ChangeTaskStateAsync(Guid organizationId, Guid taskId, TaskState state, CancellationToken cancellationToken);
    Task<bool> AssignTaskAsync(Guid organizationId, Guid taskId, Guid assigneeMembershipId, CancellationToken cancellationToken);
    Task<Guid?> CreateCommentAsync(Guid organizationId, Guid taskId, Guid authorMembershipId, string body, CancellationToken cancellationToken);
    Task<bool> ArchiveProjectAsync(Guid organizationId, Guid projectId, CancellationToken cancellationToken);
}
