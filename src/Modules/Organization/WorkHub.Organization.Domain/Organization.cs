namespace WorkHub.Organization.Domain;

/// <summary>Aggregate root for organization identity and lifecycle.</summary>
public sealed class Organization
{
    public Guid Id { get; private set; }
    public OrganizationName Name { get; private set; } = null!;
    public OrganizationSlug Slug { get; private set; } = null!;
    public DateTime CreatedAtUtc { get; private set; }

    private Organization() { }

    public static Organization Create(OrganizationName name, OrganizationSlug slug, DateTime createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(slug);
        if (createdAtUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Creation time must be UTC.", nameof(createdAtUtc));
        }

        return new Organization
        {
            Id = Guid.NewGuid(),
            Name = name,
            Slug = slug,
            CreatedAtUtc = createdAtUtc
        };
    }
}
