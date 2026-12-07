using System.Globalization;
using System.Text;

namespace WorkHub.Organization.Domain;

public sealed record OrganizationSlug
{
    public const int MaximumLength = 100;

    public string Value { get; }

    private OrganizationSlug(string value) => Value = value;

    public static OrganizationSlug FromName(OrganizationName name, long ordinal = 1)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (ordinal < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinal));
        }

        var baseSlug = Normalize(name.Value);
        var suffix = ordinal == 1 ? string.Empty : $"-{ordinal}";
        var baseLength = MaximumLength - suffix.Length;
        var shortenedBase = baseSlug[..Math.Min(baseSlug.Length, baseLength)].TrimEnd('-');
        if (shortenedBase.Length == 0)
        {
            shortenedBase = "organization"[..Math.Min("organization".Length, baseLength)];
        }

        return new OrganizationSlug(shortenedBase + suffix);
    }

    public static OrganizationSlug FromPersistence(string value)
    {
        if (!IsValid(value))
        {
            throw new InvalidOperationException("Persisted organization slug is invalid.");
        }

        return new OrganizationSlug(value);
    }

    private static string Normalize(string value)
    {
        var transliterated = value
            .Replace('İ', 'i')
            .Replace('I', 'i')
            .Replace('ı', 'i')
            .Replace('Ğ', 'g')
            .Replace('ğ', 'g')
            .Replace('Ü', 'u')
            .Replace('ü', 'u')
            .Replace('Ş', 's')
            .Replace('ş', 's')
            .Replace('Ö', 'o')
            .Replace('ö', 'o')
            .Replace('Ç', 'c')
            .Replace('ç', 'c')
            .Normalize(NormalizationForm.FormD);

        var result = new StringBuilder(transliterated.Length);
        var separatorPending = false;
        foreach (var character in transliterated)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var lower = char.ToLowerInvariant(character);
            if ((lower is >= 'a' and <= 'z') || (lower is >= '0' and <= '9'))
            {
                if (separatorPending && result.Length > 0)
                {
                    result.Append('-');
                }

                result.Append(lower);
                separatorPending = false;
            }
            else
            {
                separatorPending = result.Length > 0;
            }
        }

        return result.Length == 0 ? "organization" : result.ToString();
    }

    private static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= MaximumLength
        && value.All(character =>
            (character is >= 'a' and <= 'z')
            || (character is >= '0' and <= '9')
            || character == '-')
        && value[0] != '-'
        && value[^1] != '-';

    public override string ToString() => Value;
}
