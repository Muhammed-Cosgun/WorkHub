using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WorkHub.Organization.Application;

namespace WorkHub.Api.Composition;

public static class OrganizationEndpoints
{
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/organizations").WithTags("Organizations").RequireAuthorization();

        group.MapPost("", async (CreateOrganizationRequest request, HttpContext context,
            IOrganizationUseCases useCases, CancellationToken cancellationToken) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            var result = await useCases.CreateAsync(userId, request.Name, cancellationToken);
            return result.Succeeded
                ? Results.Created($"/api/organizations/{result.Organization!.OrganizationId}", result.Organization)
                : Results.ValidationProblem(result.Errors);
        });

        group.MapGet("", async (HttpContext context, IOrganizationUseCases useCases, CancellationToken cancellationToken) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return Results.Ok(await useCases.GetMyOrganizationsAsync(userId, cancellationToken));
        });

        group.MapGet("/{organizationId:guid}", async (Guid organizationId, HttpContext context,
            IOrganizationUseCases useCases, CancellationToken cancellationToken) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            var result = await useCases.GetDetailsAsync(organizationId, userId, cancellationToken);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        return endpoints;
    }

    private static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out userId) && userId != Guid.Empty;

    public sealed record CreateOrganizationRequest(string? Name);
}
