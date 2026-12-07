using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace WorkHub.Api.FunctionalTests;

public sealed class OrganizationApiTests(IdentityApiFixture fixture) : IClassFixture<IdentityApiFixture>
{
    [RequiresDockerFact]
    public async Task Authenticated_user_creates_organization_as_owner_and_gets_unique_slug()
    {
        using var client = await RegisterAndLoginAsync("organization-owner");
        var first = await CreateOrganizationAsync(client, "İstanbul Çalışma");
        var second = await CreateOrganizationAsync(client, "İstanbul Çalışma");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        using var firstBody = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        using var secondBody = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("istanbul-calisma", firstBody.RootElement.GetProperty("slug").GetString());
        Assert.Equal("istanbul-calisma-2", secondBody.RootElement.GetProperty("slug").GetString());
        Assert.Equal("Owner", firstBody.RootElement.GetProperty("role").GetString());
        Assert.True(Guid.TryParse(firstBody.RootElement.GetProperty("organizationId").GetString(), out _));
    }

    [RequiresDockerFact]
    public async Task Anonymous_create_is_rejected_and_invalid_names_return_validation_problem()
    {
        using var anonymous = fixture.Factory.CreateSecureClient();
        using var token = await GetAntiforgeryAsync(anonymous);
        using var denied = await PostAsync(anonymous, "/api/organizations", new { Name = "No user" }, token);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var client = await RegisterAndLoginAsync("organization-invalid");
        using var invalid = await CreateOrganizationAsync(client, "  ");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("application/problem+json", invalid.Content.Headers.ContentType?.MediaType);
    }

    [RequiresDockerFact]
    public async Task Organization_list_and_details_are_scoped_to_active_membership()
    {
        using var owner = await RegisterAndLoginAsync("organization-member-owner");
        using var other = await RegisterAndLoginAsync("organization-other-user");
        using var created = await CreateOrganizationAsync(owner, "Private to member");
        using var createdBody = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var organizationId = createdBody.RootElement.GetProperty("organizationId").GetString();

        using var ownerList = await owner.GetAsync("/api/organizations");
        using var otherList = await other.GetAsync("/api/organizations");
        using var ownerDetails = await owner.GetAsync($"/api/organizations/{organizationId}");
        using var otherDetails = await other.GetAsync($"/api/organizations/{organizationId}");
        using var unknownDetails = await other.GetAsync($"/api/organizations/{Guid.NewGuid()}");
        using var invalidId = await other.GetAsync("/api/organizations/not-a-guid");

        Assert.Equal(HttpStatusCode.OK, ownerList.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ownerDetails.StatusCode);
        Assert.Equal("Owner", JsonDocument.Parse(await ownerDetails.Content.ReadAsStringAsync()).RootElement.GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.OK, otherList.StatusCode);
        Assert.Equal(0, JsonDocument.Parse(await otherList.Content.ReadAsStringAsync()).RootElement.GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, otherDetails.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownDetails.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, invalidId.StatusCode);
    }

    private async Task<HttpClient> RegisterAndLoginAsync(string prefix)
    {
        var client = fixture.Factory.CreateSecureClient();
        var email = $"{prefix}-{Guid.NewGuid():N}@example.test";
        using var registration = await PostAuthenticatedAsync(client, "/api/auth/register", new
        {
            Email = email,
            DisplayName = "Organization Tester",
            Password = "ValidPassword!234"
        });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        using var login = await PostAuthenticatedAsync(client, "/api/auth/login", new
        {
            Email = email,
            Password = "ValidPassword!234"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return client;
    }

    private static Task<HttpResponseMessage> CreateOrganizationAsync(HttpClient client, string name) =>
        PostAuthenticatedAsync(client, "/api/organizations", new { Name = name });

    private static async Task<HttpResponseMessage> PostAuthenticatedAsync(HttpClient client, string path, object payload)
    {
        using var token = await GetAntiforgeryAsync(client);
        return await PostAsync(client, path, payload, token);
    }

    private static async Task<JsonDocument> GetAntiforgeryAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/antiforgery");
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object payload, JsonDocument token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(payload) };
        request.Headers.Add("X-WorkHub-CSRF", token.RootElement.GetProperty("requestToken").GetString());
        return await client.SendAsync(request);
    }
}
