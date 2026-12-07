using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkHub.Identity.Application;

namespace WorkHub.Persistence.Identity;

internal sealed class IdentityAccountService(
    UserManager<WorkHubIdentityUser> userManager,
    SignInManager<WorkHubIdentityUser> signInManager) : IIdentityAccountService
{
    public async Task<IdentityOperationResult> RegisterAsync(
        RegisterUserRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var validationErrors = RegistrationRequestValidator.Validate(
            request.Email,
            request.DisplayName,
            request.Password);
        if (validationErrors.Count > 0)
        {
            return IdentityOperationResult.Failure(validationErrors);
        }

        var email = request.Email.Trim();
        var user = new WorkHubIdentityUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DisplayName = request.DisplayName.Trim(),
            EmailConfirmed = false,
            LockoutEnabled = true
        };

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, request.Password);
        }
        catch (DbUpdateException exception) when (IsDuplicateIdentityKey(exception))
        {
            return IdentityOperationResult.Failure(new Dictionary<string, string[]>
            {
                ["email"] = ["Registration could not be completed with the supplied details."]
            });
        }
        if (!result.Succeeded)
        {
            return IdentityOperationResult.Failure(MapErrors(result.Errors));
        }

        return IdentityOperationResult.Success(ToProfile(user));
    }

    public async Task<IdentityOperationResult> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var email = request.Email?.Trim() ?? string.Empty;
        var result = await signInManager.PasswordSignInAsync(
            email,
            request.Password ?? string.Empty,
            isPersistent: false,
            lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            return GenericLoginFailure();
        }

        var profile = await FindUserByEmailAsync(email);
        if (profile is null)
        {
            await signInManager.SignOutAsync();
            return GenericLoginFailure();
        }

        return IdentityOperationResult.Success(profile);
    }

    public async Task LogoutAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await signInManager.SignOutAsync();
    }

    public async Task<UserProfile?> FindUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await userManager.FindByIdAsync(userId.ToString());
        return user is null ? null : ToProfile(user);
    }

    private static UserProfile ToProfile(WorkHubIdentityUser user) =>
        new(user.Id, user.Email ?? string.Empty, user.DisplayName);

    private async Task<UserProfile?> FindUserByEmailAsync(string email)
    {
        var user = await userManager.FindByEmailAsync(email);
        return user is null ? null : ToProfile(user);
    }

    private static IdentityOperationResult GenericLoginFailure() =>
        IdentityOperationResult.Failure(new Dictionary<string, string[]>
        {
            ["credentials"] = ["Email or password is incorrect."]
        });

    private static IReadOnlyDictionary<string, string[]> MapErrors(IEnumerable<IdentityError> identityErrors)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var error in identityErrors)
        {
            var field = error.Code switch
            {
                "InvalidEmail" => "email",
                "DuplicateEmail" or "DuplicateUserName" => "email",
                "PasswordTooShort" or "PasswordRequiresNonAlphanumeric" or "PasswordRequiresDigit"
                    or "PasswordRequiresLower" or "PasswordRequiresUpper" or "PasswordRequiresUniqueChars" => "password",
                _ => "registration"
            };
            var message = error.Code switch
            {
                "InvalidEmail" => "Enter a valid email address.",
                "DuplicateEmail" or "DuplicateUserName" => "Registration could not be completed with the supplied details.",
                "PasswordTooShort" => "Password does not meet the configured length requirement.",
                "PasswordRequiresNonAlphanumeric" => "Password must contain a symbol.",
                "PasswordRequiresDigit" => "Password must contain a number.",
                "PasswordRequiresLower" => "Password must contain a lowercase letter.",
                "PasswordRequiresUpper" => "Password must contain an uppercase letter.",
                "PasswordRequiresUniqueChars" => "Password must contain more unique characters.",
                _ => "Registration could not be completed with the supplied details."
            };

            if (!errors.TryGetValue(field, out var fieldErrors))
            {
                fieldErrors = [];
                errors.Add(field, fieldErrors);
            }

            fieldErrors.Add(message);
        }

        return errors.ToDictionary(pair => pair.Key, pair => pair.Value.Distinct().ToArray());
    }

    private static bool IsDuplicateIdentityKey(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "EmailIndex" or "UserNameIndex"
        };
}
