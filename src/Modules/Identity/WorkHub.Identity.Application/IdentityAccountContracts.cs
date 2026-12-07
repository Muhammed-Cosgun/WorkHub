namespace WorkHub.Identity.Application;

public sealed record RegisterUserRequest(string Email, string DisplayName, string Password);

public sealed record LoginRequest(string Email, string Password);

public sealed record UserProfile(Guid UserId, string Email, string DisplayName);

public sealed record IdentityOperationResult(
    bool Succeeded,
    UserProfile? User,
    IReadOnlyDictionary<string, string[]> Errors)
{
    public static IdentityOperationResult Success(UserProfile? user = null) =>
        new(true, user, new Dictionary<string, string[]>());

    public static IdentityOperationResult Failure(IReadOnlyDictionary<string, string[]> errors) =>
        new(false, null, errors);
}

public interface IIdentityAccountService
{
    Task<IdentityOperationResult> RegisterAsync(RegisterUserRequest request, CancellationToken cancellationToken);

    Task<IdentityOperationResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken);

    Task LogoutAsync(CancellationToken cancellationToken);

    Task<UserProfile?> FindUserAsync(Guid userId, CancellationToken cancellationToken);
}
