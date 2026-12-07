namespace WorkHub.WorkManagement.Domain;

public enum TaskStatus { Todo = 0, InProgress = 1, Done = 2 }
public enum TaskPriority { Low = 0, Medium = 1, High = 2, Urgent = 3 }

public sealed record TaskTitle
{
    public const int MaximumLength = 200;
    public string Value { get; }
    private TaskTitle(string value) => Value = value;

    public static bool TryCreate(string? value, out TaskTitle? title)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > MaximumLength)
        {
            title = null;
            return false;
        }
        title = new TaskTitle(normalized);
        return true;
    }

    public static TaskTitle FromPersistence(string value) => TryCreate(value, out var title)
        ? title!
        : throw new InvalidOperationException("Persisted task title is invalid.");
}

/// <summary>Task aggregate root. Assignee references a tenant Membership by id, not a foreign Organization entity.</summary>
public sealed class TaskItem
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid ProjectId { get; private set; }
    public TaskTitle Title { get; private set; } = null!;
    public string? Description { get; private set; }
    public TaskStatus Status { get; private set; }
    public TaskPriority Priority { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public Guid? AssigneeMembershipId { get; private set; }
    public long Version { get; private set; } = 1;

    private TaskItem() { }

    public static TaskItem Create(Guid organizationId, Guid projectId, TaskTitle title, string? description,
        Guid createdByUserId, Guid? assigneeMembershipId, TaskPriority priority, DateTime nowUtc)
    {
        if (organizationId == Guid.Empty || projectId == Guid.Empty || createdByUserId == Guid.Empty)
            throw new ArgumentException("Organization, project, and creator ids are required.");
        ArgumentNullException.ThrowIfNull(title);
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
        ValidateDescription(description);
        EnsureUtc(nowUtc);
        return new TaskItem
        {
            Id = Guid.NewGuid(), OrganizationId = organizationId, ProjectId = projectId,
            Title = title, Description = NormalizeDescription(description), Status = TaskStatus.Todo,
            Priority = priority, CreatedAtUtc = nowUtc, UpdatedAtUtc = nowUtc,
            CreatedByUserId = createdByUserId, AssigneeMembershipId = assigneeMembershipId
        };
    }

    public void Update(string? title, string? description, TaskPriority priority, DateTime nowUtc)
    {
        if (!TaskTitle.TryCreate(title, out var taskTitle)) throw new ArgumentException("Task title is required and must be at most 200 characters.", nameof(title));
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
        ValidateDescription(description);
        EnsureUtc(nowUtc);
        Title = taskTitle!;
        Description = NormalizeDescription(description);
        Priority = priority;
        Touch(nowUtc);
    }

    public void ChangeStatus(TaskStatus status, DateTime nowUtc)
    {
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status));
        EnsureUtc(nowUtc);
        Status = status;
        Touch(nowUtc);
    }

    public void Assign(Guid membershipId, DateTime nowUtc)
    {
        if (membershipId == Guid.Empty) throw new ArgumentException("Membership id is required.", nameof(membershipId));
        EnsureUtc(nowUtc);
        AssigneeMembershipId = membershipId;
        Touch(nowUtc);
    }

    public void Unassign(DateTime nowUtc)
    {
        EnsureUtc(nowUtc);
        AssigneeMembershipId = null;
        Touch(nowUtc);
    }

    private void Touch(DateTime nowUtc)
    {
        UpdatedAtUtc = nowUtc;
        Version++;
    }
    private static string? NormalizeDescription(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static void ValidateDescription(string? value)
    {
        if (value?.Length > 10000) throw new ArgumentException("Description must be at most 10000 characters.", nameof(value));
    }
    private static void EnsureUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc) throw new ArgumentException("Timestamp must be UTC.", nameof(value));
    }
}
