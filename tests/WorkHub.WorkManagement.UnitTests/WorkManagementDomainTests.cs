using WorkHub.WorkManagement.Domain;
using WorkTaskStatus = WorkHub.WorkManagement.Domain.TaskStatus;

namespace WorkHub.WorkManagement.UnitTests;

public sealed class WorkManagementDomainTests
{
    [Fact]
    public void Project_name_is_trimmed_and_rejects_empty_or_overlong_values()
    {
        Assert.True(ProjectName.TryCreate("  Roadmap  ", out var name));
        Assert.Equal("Roadmap", name!.Value);
        Assert.False(ProjectName.TryCreate(" ", out _));
        Assert.False(ProjectName.TryCreate(new string('x', ProjectName.MaximumLength + 1), out _));
    }

    [Fact]
    public void Project_creation_requires_organization_and_utc_timestamp()
    {
        Assert.True(ProjectName.TryCreate("Launch", out var name));
        var project = Project.Create(Guid.NewGuid(), name!, null, DateTime.UtcNow);
        Assert.Equal(ProjectStatus.Active, project.Status);
        Assert.Throws<ArgumentException>(() => Project.Create(Guid.Empty, name!, null, DateTime.UtcNow));
        Assert.Throws<ArgumentException>(() => Project.Create(Guid.NewGuid(), name!, null, DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void Task_creation_has_valid_tenant_and_defaults_are_supplied_by_domain_values()
    {
        Assert.True(TaskTitle.TryCreate("  Add tests  ", out var title));
        var task = TaskItem.Create(Guid.NewGuid(), Guid.NewGuid(), title!, "  Details  ", Guid.NewGuid(), null,
            TaskPriority.Medium, DateTime.UtcNow);
        Assert.Equal("Add tests", task.Title.Value);
        Assert.Equal("Details", task.Description);
        Assert.Equal(WorkTaskStatus.Todo, task.Status);
        Assert.Equal(TaskPriority.Medium, task.Priority);
        Assert.Equal(1, task.Version);
    }

    [Fact]
    public void Task_rejects_invalid_title_priority_and_identifiers()
    {
        Assert.False(TaskTitle.TryCreate(" ", out _));
        Assert.False(TaskTitle.TryCreate(new string('x', TaskTitle.MaximumLength + 1), out _));
        Assert.Throws<ArgumentException>(() => TaskItem.Create(Guid.Empty, Guid.NewGuid(),
            TaskTitle.FromPersistence("Task"), null, Guid.NewGuid(), null, TaskPriority.Medium, DateTime.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaskItem.Create(Guid.NewGuid(), Guid.NewGuid(),
            TaskTitle.FromPersistence("Task"), null, Guid.NewGuid(), null, (TaskPriority)99, DateTime.UtcNow));
    }

    [Fact]
    public void Task_status_changes_are_free_and_advance_optimistic_version()
    {
        var task = NewTask();
        task.ChangeStatus(WorkTaskStatus.Done, DateTime.UtcNow);
        Assert.Equal(WorkTaskStatus.Done, task.Status);
        Assert.Equal(2, task.Version);
        task.ChangeStatus(WorkTaskStatus.InProgress, DateTime.UtcNow);
        Assert.Equal(WorkTaskStatus.InProgress, task.Status);
        Assert.Equal(3, task.Version);
    }

    [Fact]
    public void Task_priority_and_assignment_changes_validate_and_advance_version()
    {
        var task = NewTask();
        var membershipId = Guid.NewGuid();
        task.Assign(membershipId, DateTime.UtcNow);
        Assert.Equal(membershipId, task.AssigneeMembershipId);
        task.Update("Updated", "Description", TaskPriority.Urgent, DateTime.UtcNow);
        Assert.Equal(TaskPriority.Urgent, task.Priority);
        Assert.Equal(3, task.Version);
        task.Unassign(DateTime.UtcNow);
        Assert.Null(task.AssigneeMembershipId);
        Assert.Equal(4, task.Version);
        Assert.Throws<ArgumentOutOfRangeException>(() => task.ChangeStatus((WorkTaskStatus)77, DateTime.UtcNow));
    }

    private static TaskItem NewTask() => TaskItem.Create(Guid.NewGuid(), Guid.NewGuid(), TaskTitle.FromPersistence("Task"),
        null, Guid.NewGuid(), null, TaskPriority.Medium, DateTime.UtcNow);
}
