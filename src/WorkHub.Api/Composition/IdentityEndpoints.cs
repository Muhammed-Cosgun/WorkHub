using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WorkHub.Identity.Application;

namespace WorkHub.Api.Composition;

public static class IdentityEndpoints
{
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/api/auth").WithTags("Authentication");

        auth.MapGet("antiforgery", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            context.Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
            context.Response.Headers.Pragma = "no-cache";
            context.Response.Headers.Expires = "0";
            return Results.Ok(new AntiforgeryResponse(tokens.RequestToken ?? string.Empty));
        }).AllowAnonymous();

        auth.MapPost("register", async (
            RegisterUserRequest request,
            IIdentityAccountService identity,
            CancellationToken cancellationToken) =>
        {
            var errors = RegistrationRequestValidator.Validate(request.Email, request.DisplayName, request.Password);
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var result = await identity.RegisterAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.ValidationProblem(result.Errors);
            }

            return Results.Created("/api/auth/me", result.User);
        })
            .AllowAnonymous()
            .RequireRateLimiting("identity-register");

        auth.MapPost("login", async (
            LoginRequest request,
            IIdentityAccountService identity,
            CancellationToken cancellationToken) =>
        {
            var result = await identity.LoginAsync(request, cancellationToken);
            return result.Succeeded
                ? Results.Ok(result.User)
                : Results.Problem(
                    statusCode: StatusCodes.Status401Unauthorized,
                    title: "Email or password is incorrect.");
        })
            .AllowAnonymous()
            .RequireRateLimiting("identity-login");

        auth.MapPost("logout", async (
            IIdentityAccountService identity,
            CancellationToken cancellationToken) =>
        {
            await identity.LogoutAsync(cancellationToken);
            return Results.NoContent();
        })
            .RequireAuthorization();

        auth.MapGet("me", async (
            HttpContext context,
            IIdentityAccountService identity,
            CancellationToken cancellationToken) =>
        {
            var claimValue = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(claimValue, out var userId))
            {
                return Results.Unauthorized();
            }

            var user = await identity.FindUserAsync(userId, cancellationToken);
            return user is null ? Results.Unauthorized() : Results.Ok(user);
        }).RequireAuthorization();

        return endpoints;
    }

    private sealed record AntiforgeryResponse(string RequestToken);
}
