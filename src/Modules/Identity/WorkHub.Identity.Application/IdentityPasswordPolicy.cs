namespace WorkHub.Identity.Application;

public static class IdentityPasswordPolicy
{
    public const int RequiredLength = 12;
    public const int RequiredUniqueCharacters = 5;

    public static bool IsCompliant(string? password) =>
        !string.IsNullOrEmpty(password)
        && password.Length >= RequiredLength
        && password.Distinct().Count() >= RequiredUniqueCharacters
        && password.Any(char.IsDigit)
        && password.Any(char.IsLower)
        && password.Any(char.IsUpper)
        && password.Any(character => !char.IsLetterOrDigit(character));
}
