namespace WorkHub.Organization.Domain;

public sealed record OrganizationName
{
    public const int MaximumLength = 100;

    public string Value { get; }

    private OrganizationName(string value) => Value = value;

    public static bool TryCreate(string? value, out OrganizationName? name)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > MaximumLength)
        {
            name = null;
            return false;
        }

        name = new OrganizationName(normalized);
        return true;
    }

    public static OrganizationName FromPersistence(string value) =>
        TryCreate(value, out var name)
            ? name!
            : throw new InvalidOperationException("Persisted organization name is invalid.");

    public override string ToString() => Value;
}
