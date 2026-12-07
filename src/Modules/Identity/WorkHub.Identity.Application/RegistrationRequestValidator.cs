using System.Net.Mail;

namespace WorkHub.Identity.Application;

public static class RegistrationRequestValidator
{
    public static IReadOnlyDictionary<string, string[]> Validate(
        string? email,
        string? displayName,
        string? password)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(email))
        {
            Add("email", "Email is required.");
        }
        else
        {
            try
            {
                var address = new MailAddress(email.Trim());
                if (!string.Equals(address.Address, email.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    Add("email", "Enter a valid email address.");
                }
            }
            catch (FormatException)
            {
                Add("email", "Enter a valid email address.");
            }
        }

        if (string.IsNullOrWhiteSpace(displayName))
        {
            Add("displayName", "Display name is required.");
        }
        else if (displayName.Trim().Length > 100)
        {
            Add("displayName", "Display name must be 100 characters or fewer.");
        }

        if (string.IsNullOrEmpty(password))
        {
            Add("password", "Password is required.");
        }

        return errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());

        void Add(string field, string message)
        {
            if (!errors.TryGetValue(field, out var fieldErrors))
            {
                fieldErrors = [];
                errors.Add(field, fieldErrors);
            }

            fieldErrors.Add(message);
        }
    }
}
