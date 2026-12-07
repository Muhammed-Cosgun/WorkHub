namespace WorkHub.WorkManagement.Domain;

public enum ProjectStatus { Active = 0, Archived = 1 }

public sealed record ProjectName
{
    public const int MaximumLength = 150;
    public string Value { get; }
    private ProjectName(string value) => Value = value;

    public static bool TryCreate(string? value, out ProjectName? name)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > MaximumLength)
        {
            name = null;
            return false;
        }
        name = new ProjectName(normalized);
        return true;
    }

    public static ProjectName FromPersistence(string value) => TryCreate(value, out var name)
        ? name!
        : throw new InvalidOperationException("Persisted project name is invalid.");
}

/// <summary>Project aggregate root; it stores tenant identity without depending on the Organization model.</summary>
public sealed class Project
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public ProjectName Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public ProjectStatus Status { get; private set; }

    private Project() { }

    public static Project Create(Guid organizationId, ProjectName name, string? description, DateTime nowUtc)
    {
        if (organizationId == Guid.Empty) throw new ArgumentException("Organization id is required.", nameof(organizationId));
        ArgumentNullException.ThrowIfNull(name);
        ValidateDescription(description);
        EnsureUtc(nowUtc);
        return new Project
        {
            Id = Guid.NewGuid(), OrganizationId = organizationId, Name = name,
            Description = NormalizeDescription(description), CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc, Status = ProjectStatus.Active
        };
    }

    public void Archive(DateTime nowUtc)
    {
        EnsureUtc(nowUtc);
        Status = ProjectStatus.Archived;
        UpdatedAtUtc = nowUtc;
    }

    public void Reactivate(DateTime nowUtc)
    {
        EnsureUtc(nowUtc);
        Status = ProjectStatus.Active;
        UpdatedAtUtc = nowUtc;
    }

    private static string? NormalizeDescription(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static void ValidateDescription(string? value)
    {
        if (value?.Length > 4000) throw new ArgumentException("Description must be at most 4000 characters.", nameof(value));
    }
    private static void EnsureUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc) throw new ArgumentException("Timestamp must be UTC.", nameof(value));
    }
}
