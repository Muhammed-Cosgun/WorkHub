using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WorkHub.WorkManagement.Application;

namespace WorkHub.Api.Composition;

public static class WorkManagementEndpoints
{
    public static IEndpointRouteBuilder MapWorkManagementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var projects = endpoints.MapGroup("/api/organizations/{organizationId:guid}/projects")
            .WithTags("Projects").RequireAuthorization();
        projects.MapPost("", async (Guid organizationId, CreateProjectRequest request, HttpContext context,
            IWorkManagementUseCases useCases, CancellationToken ct) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return ToHttp(await useCases.CreateProjectAsync(organizationId, userId,
                new CreateProjectCommand(request.Name, request.Description), ct),
                result => Results.Created($"/api/organizations/{organizationId}/projects/{result.ProjectId}", result));
        });
        projects.MapGet("", async (Guid organizationId, HttpContext context, IWorkManagementUseCases useCases, CancellationToken ct) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return ToHttp(await useCases.GetProjectsAsync(organizationId, userId, ct), Results.Ok);
        });
        projects.MapGet("/{projectId:guid}", async (Guid organizationId, Guid projectId, HttpContext context,
            IWorkManagementUseCases useCases, CancellationToken ct) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return ToHttp(await useCases.GetProjectDetailsAsync(organizationId, projectId, userId, ct), Results.Ok);
        });

        var tasks = projects.MapGroup("/{projectId:guid}/tasks").WithTags("Tasks");
        tasks.MapPost("", async (Guid organizationId, Guid projectId, CreateTaskRequest request, HttpContext context,
            IWorkManagementUseCases useCases, CancellationToken ct) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return ToHttp(await useCases.CreateTaskAsync(organizationId, projectId, userId,
                new CreateTaskCommand(request.Title, request.Description, request.Priority, request.AssigneeUserId), ct),
                result => Results.Created($"/api/organizations/{organizationId}/projects/{projectId}/tasks/{result.TaskId}", result));
        });
        tasks.MapGet("", async (Guid organizationId, Guid projectId, HttpContext context, IWorkManagementUseCases useCases, CancellationToken ct) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return ToHttp(await useCases.GetTasksAsync(organizationId, projectId, userId, ct), Results.Ok);
        });
        tasks.MapGet("/{taskId:guid}", async (Guid organizationId, Guid projectId, Guid taskId, HttpContext context,
            IWorkManagementUseCases useCases, CancellationToken ct) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return ToHttp(await useCases.GetTaskDetailsAsync(organizationId, projectId, taskId, userId, ct), Results.Ok);
        });
        tasks.MapPut("/{taskId:guid}", async (Guid organizationId, Guid projectId, Guid taskId, UpdateTaskRequest request,
            HttpContext context, IWorkManagementUseCases useCases, CancellationToken ct) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return ToHttp(await useCases.UpdateTaskAsync(organizationId, projectId, taskId, userId,
                new UpdateTaskCommand(request.Title, request.Description, request.Priority, request.Version), ct), Results.Ok);
        });
        tasks.MapPatch("/{taskId:guid}/status", async (Guid organizationId, Guid projectId, Guid taskId, UpdateTaskStatusRequest request,
            HttpContext context, IWorkManagementUseCases useCases, CancellationToken ct) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return ToHttp(await useCases.UpdateTaskStatusAsync(organizationId, projectId, taskId, userId,
                request.Status, request.Version, ct), Results.Ok);
        });
        tasks.MapPut("/{taskId:guid}/assignee", async (Guid organizationId, Guid projectId, Guid taskId, AssignTaskRequest request,
            HttpContext context, IWorkManagementUseCases useCases, CancellationToken ct) =>
        {
            if (!TryGetUserId(context.User, out var userId)) return Results.Unauthorized();
            return ToHttp(await useCases.AssignTaskAsync(organizationId, projectId, taskId, userId,
                request.AssigneeUserId, request.Version, ct), Results.Ok);
        });

        return endpoints;
    }

    private static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out userId) && userId != Guid.Empty;

    private static IResult ToHttp<T>(WorkManagementResult<T> result, Func<T, IResult>? success = null)
    {
        if (result.Succeeded) return success is null ? Results.Ok(result.Value) : success(result.Value!);
        return result.ErrorCode switch
        {
            "forbidden" => Results.Forbid(),
            "notFound" => Results.NotFound(),
            "conflict" => Results.Conflict(new { error = result.Error }),
            _ => Results.ValidationProblem(new Dictionary<string, string[]> { ["request"] = [result.Error ?? "Invalid request."] })
        };
    }

    public sealed record CreateProjectRequest(string? Name, string? Description);
    public sealed record CreateTaskRequest(string? Title, string? Description, string? Priority, Guid? AssigneeUserId);
    public sealed record UpdateTaskRequest(string? Title, string? Description, string? Priority, long Version);
    public sealed record UpdateTaskStatusRequest(string? Status, long Version);
    public sealed record AssignTaskRequest(Guid? AssigneeUserId, long Version);
}
