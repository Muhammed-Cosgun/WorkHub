using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WorkHub.Organization.Domain;
using WorkHub.Persistence;

namespace WorkHub.Api.FunctionalTests;

public sealed class WorkManagementApiTests(IdentityApiFixture fixture) : IClassFixture<IdentityApiFixture>
{
    [RequiresDockerFact]
    public async Task Owner_creates_project_and_tasks_and_can_update_status_and_assignment()
    {
        using var owner = await RegisterAndLoginAsync("wm-owner");
        var userId = await CurrentUserIdAsync(owner);
        var organizationId = await CreateOrganizationAsync(owner, "Project Organization");
        using var createdProject = await PostAsync(owner, $"/api/organizations/{organizationId}/projects", new { Name = "  Launch Plan ", Description = "First project" });
        Assert.Equal(HttpStatusCode.Created, createdProject.StatusCode);
        using var projectBody = JsonDocument.Parse(await createdProject.Content.ReadAsStringAsync());
        var projectId = projectBody.RootElement.GetProperty("projectId").GetString();
        Assert.Equal("Launch Plan", projectBody.RootElement.GetProperty("name").GetString());

        using var createdTask = await PostAsync(owner, $"/api/organizations/{organizationId}/projects/{projectId}/tasks", new
        {
            Title = "Add acceptance tests", Description = "  Cover the full flow ", AssigneeUserId = userId
        });
        Assert.Equal(HttpStatusCode.Created, createdTask.StatusCode);
        using var taskBody = JsonDocument.Parse(await createdTask.Content.ReadAsStringAsync());
        var taskId = taskBody.RootElement.GetProperty("taskId").GetString();
        Assert.Equal("Todo", taskBody.RootElement.GetProperty("status").GetString());
        Assert.Equal("Medium", taskBody.RootElement.GetProperty("priority").GetString());
        Assert.Equal(userId, taskBody.RootElement.GetProperty("assigneeUserId").GetGuid());
        Assert.Equal(1, taskBody.RootElement.GetProperty("version").GetInt64());

        using var changedStatus = await PatchAsync(owner, $"/api/organizations/{organizationId}/projects/{projectId}/tasks/{taskId}/status",
            new { Status = "Done", Version = 1 });
        Assert.Equal(HttpStatusCode.OK, changedStatus.StatusCode);
        using var statusBody = JsonDocument.Parse(await changedStatus.Content.ReadAsStringAsync());
        Assert.Equal("Done", statusBody.RootElement.GetProperty("status").GetString());
        Assert.Equal(2, statusBody.RootElement.GetProperty("version").GetInt64());

        using var updated = await PutAsync(owner, $"/api/organizations/{organizationId}/projects/{projectId}/tasks/{taskId}",
            new { Title = "Acceptance tests", Description = "Complete", Priority = "High", Version = 2 });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedBody = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.Equal("High", updatedBody.RootElement.GetProperty("priority").GetString());
        Assert.Equal(3, updatedBody.RootElement.GetProperty("version").GetInt64());

        using var unassigned = await PutAsync(owner, $"/api/organizations/{organizationId}/projects/{projectId}/tasks/{taskId}/assignee",
            new { AssigneeUserId = (Guid?)null, Version = 3 });
        Assert.Equal(HttpStatusCode.OK, unassigned.StatusCode);
        using var unassignedBody = JsonDocument.Parse(await unassigned.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, unassignedBody.RootElement.GetProperty("assigneeUserId").ValueKind);
        using var projectList = await owner.GetAsync($"/api/organizations/{organizationId}/projects");
        using var projectDetails = await owner.GetAsync($"/api/organizations/{organizationId}/projects/{projectId}");
        using var taskList = await owner.GetAsync($"/api/organizations/{organizationId}/projects/{projectId}/tasks");
        Assert.Equal(HttpStatusCode.OK, projectList.StatusCode);
        Assert.Equal(HttpStatusCode.OK, projectDetails.StatusCode);
        Assert.Equal(HttpStatusCode.OK, taskList.StatusCode);
        Assert.Equal(1, JsonDocument.Parse(await taskList.Content.ReadAsStringAsync()).RootElement.GetArrayLength());
    }

    [RequiresDockerFact]
    public async Task Nonmember_cannot_read_or_mutate_another_organizations_project_or_task()
    {
        using var ownerA = await RegisterAndLoginAsync("wm-tenant-a");
        var organizationA = await CreateOrganizationAsync(ownerA, "Tenant A");
        var (projectA, taskA) = await CreateProjectAndTaskAsync(ownerA, organizationA);

        using var ownerB = await RegisterAndLoginAsync("wm-tenant-b");
        var organizationB = await CreateOrganizationAsync(ownerB, "Tenant B");
        var projectB = await CreateProjectAsync(ownerB, organizationB);

        using var foreignProject = await ownerB.GetAsync($"/api/organizations/{organizationA}/projects/{projectA}");
        using var wrongTenantProject = await ownerA.GetAsync($"/api/organizations/{organizationB}/projects/{projectB}");
        using var foreignTask = await ownerB.GetAsync($"/api/organizations/{organizationA}/projects/{projectA}/tasks/{taskA}");
        using var foreignList = await ownerB.GetAsync($"/api/organizations/{organizationA}/projects/{projectA}/tasks");
        using var foreignUpdate = await PutAsync(ownerB, $"/api/organizations/{organizationA}/projects/{projectA}/tasks/{taskA}",
            new { Title = "Intrusion", Description = "x", Priority = "Urgent", Version = 1 });
        using var foreignAssign = await PutAsync(ownerB, $"/api/organizations/{organizationA}/projects/{projectA}/tasks/{taskA}/assignee",
            new { AssigneeUserId = (Guid?)null, Version = 1 });
        using var unknownProject = await ownerA.GetAsync($"/api/organizations/{organizationA}/projects/{Guid.NewGuid()}");
        using var unknownTask = await ownerA.GetAsync($"/api/organizations/{organizationA}/projects/{projectA}/tasks/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Forbidden, foreignProject.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, wrongTenantProject.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreignTask.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreignList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreignUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreignAssign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownProject.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownTask.StatusCode);
    }

    [RequiresDockerFact]
    public async Task Assignee_must_be_an_active_member_of_the_same_organization()
    {
        using var owner = await RegisterAndLoginAsync("wm-assignment-owner");
        var organizationId = await CreateOrganizationAsync(owner, "Assignment Organization");
        var projectId = await CreateProjectAsync(owner, organizationId);
        using var outsider = await RegisterAndLoginAsync("wm-assignment-outsider");
        var outsiderId = await CurrentUserIdAsync(outsider);

        using var invalidCreate = await PostAsync(owner, $"/api/organizations/{organizationId}/projects/{projectId}/tasks", new
        {
            Title = "Invalid assignment", Priority = "Medium", AssigneeUserId = outsiderId
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidCreate.StatusCode);

        using var created = await PostAsync(owner, $"/api/organizations/{organizationId}/projects/{projectId}/tasks", new { Title = "Valid task" });
        using var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var taskId = body.RootElement.GetProperty("taskId").GetString();
        using var invalidAssign = await PutAsync(owner, $"/api/organizations/{organizationId}/projects/{projectId}/tasks/{taskId}/assignee",
            new { AssigneeUserId = outsiderId, Version = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, invalidAssign.StatusCode);
    }

    [RequiresDockerFact]
    public async Task Anonymous_and_member_without_project_admin_role_are_denied_project_creation()
    {
        using var anonymous = fixture.Factory.CreateSecureClient();
        using var anonymousToken = await GetTokenAsync(anonymous);
        using var anonymousResponse = await SendWithTokenAsync(anonymous, HttpMethod.Post, "/api/organizations/00000000-0000-0000-0000-000000000001/projects",
            new { Name = "No" }, anonymousToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var owner = await RegisterAndLoginAsync("wm-role-owner");
        var organizationId = await CreateOrganizationAsync(owner, "Role Organization");
        using var memberClient = await RegisterAndLoginAsync("wm-role-member");
        var memberId = await CurrentUserIdAsync(memberClient);
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WorkHubDbContext>();
            db.Add(Membership.Create(Guid.Parse(organizationId), memberId, OrganizationRole.Member, DateTime.UtcNow));
            await db.SaveChangesAsync();
        }
        using var denied = await PostAsync(memberClient, $"/api/organizations/{organizationId}/projects", new { Name = "Not allowed" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    private async Task<HttpClient> RegisterAndLoginAsync(string prefix)
    {
        var client = fixture.Factory.CreateSecureClient();
        var email = $"{prefix}-{Guid.NewGuid():N}@example.test";
        using var registration = await PostAsync(client, "/api/auth/register", new { Email = email, DisplayName = "Work Tester", Password = "ValidPassword!234" });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        using var login = await PostAsync(client, "/api/auth/login", new { Email = email, Password = "ValidPassword!234" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return client;
    }

    private async Task<string> CreateOrganizationAsync(HttpClient client, string name)
    {
        using var response = await PostAsync(client, "/api/organizations", new { Name = name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("organizationId").GetString()!;
    }

    private async Task<string> CreateProjectAsync(HttpClient client, string organizationId)
    {
        using var response = await PostAsync(client, $"/api/organizations/{organizationId}/projects", new { Name = $"Project {Guid.NewGuid():N}" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("projectId").GetString()!;
    }

    private async Task<(string ProjectId, string TaskId)> CreateProjectAndTaskAsync(HttpClient client, string organizationId)
    {
        var projectId = await CreateProjectAsync(client, organizationId);
        using var response = await PostAsync(client, $"/api/organizations/{organizationId}/projects/{projectId}/tasks", new { Title = "Tenant task" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (projectId, body.RootElement.GetProperty("taskId").GetString()!);
    }

    private static async Task<Guid> CurrentUserIdAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/me");
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("userId").GetGuid();
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object payload) =>
        await SendWithTokenAsync(client, HttpMethod.Post, path, payload, await GetTokenAsync(client));
    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, string path, object payload) =>
        await SendWithTokenAsync(client, HttpMethod.Put, path, payload, await GetTokenAsync(client));
    private static async Task<HttpResponseMessage> PatchAsync(HttpClient client, string path, object payload) =>
        await SendWithTokenAsync(client, HttpMethod.Patch, path, payload, await GetTokenAsync(client));

    private static async Task<JsonDocument> GetTokenAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/antiforgery");
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> SendWithTokenAsync(HttpClient client, HttpMethod method, string path,
        object payload, JsonDocument token)
    {
        using (token)
        using (var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(payload) })
        {
            request.Headers.Add("X-WorkHub-CSRF", token.RootElement.GetProperty("requestToken").GetString());
            return await client.SendAsync(request);
        }
    }
}
