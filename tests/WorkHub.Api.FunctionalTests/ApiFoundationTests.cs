using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WorkHub.Api.Composition;

namespace WorkHub.Api.FunctionalTests;

public sealed class ApiFoundationTests(WorkHubApiFactory factory) : IClassFixture<WorkHubApiFactory>
{
    [Fact]
    public async Task Live_health_check_succeeds_without_database_access()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("healthy", body.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Unmapped_route_returns_problem_details_without_server_diagnostics()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/not-a-real-route");
        var content = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(content);
        Assert.Equal(404, body.RootElement.GetProperty("status").GetInt32());
        Assert.True(body.RootElement.TryGetProperty("title", out _));
        Assert.DoesNotContain("stacktrace", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sql", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Missing_cors_origins_do_not_allow_arbitrary_origins()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("Origin", "https://untrusted.example");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Responses_include_baseline_security_headers()
    {
        using var client = factory.CreateSecureClient();

        using var response = await client.GetAsync("/health/live");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("camera=()", response.Headers.GetValues("Permissions-Policy").Single());
        Assert.Contains("max-age=31536000", response.Headers.GetValues("Strict-Transport-Security").Single());
    }

    [Fact]
    public async Task Registration_endpoint_applies_a_client_rate_limit()
    {
        using var limitedFactory = new WorkHubApiFactory();
        using var client = limitedFactory.CreateSecureClient();
        using var tokenResponse = await client.GetAsync("/api/auth/antiforgery");
        using var tokenBody = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
        var token = tokenBody.RootElement.GetProperty("requestToken").GetString();
        HttpResponseMessage? last = null;

        for (var attempt = 0; attempt < 21; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
            {
                Content = JsonContent.Create(new { Email = "invalid", DisplayName = "", Password = "" })
            };
            request.Headers.Add("X-WorkHub-CSRF", token);
            last?.Dispose();
            last = await client.SendAsync(request);
        }

        using (last)
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
            Assert.Contains("X-Content-Type-Options", last.Headers.Select(header => header.Key));
        }
    }

    [Fact]
    public void Wildcard_cors_origin_is_rejected()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = "*"
            })
            .Build();

        Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddWorkHubApi(configuration));
    }

    [Fact]
    public void Insecure_http_cors_origin_is_rejected()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = "http://spa.example.test"
            })
            .Build();

        Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddWorkHubApi(configuration));
    }

    [Fact]
    public async Task Antiforgery_endpoint_issues_secure_cookie_and_disables_caching()
    {
        using var client = factory.CreateSecureClient();

        using var response = await client.GetAsync("/api/auth/antiforgery");
        var setCookies = response.Headers.GetValues("Set-Cookie").ToArray();
        var antiforgeryCookie = Assert.Single(setCookies,
            value => value.StartsWith("__Host-WorkHub.Antiforgery=", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store, no-cache, max-age=0", response.Headers.CacheControl?.ToString());
        Assert.Contains("httponly", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/api/auth/register")]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/logout")]
    public async Task Unsafe_auth_requests_without_antiforgery_token_are_rejected(string path)
    {
        using var client = factory.CreateSecureClient();

        using var response = await client.PostAsync(path, null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Valid_antiforgery_token_reaches_registration_validation()
    {
        using var client = factory.CreateSecureClient();
        using var tokenResponse = await client.GetAsync("/api/auth/antiforgery");
        using var tokenBody = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(new { Email = "bad", DisplayName = " ", Password = " " })
        };
        request.Headers.Add("X-WorkHub-CSRF", tokenBody.RootElement.GetProperty("requestToken").GetString());

        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("errors", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("email", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("displayName", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Configured_cors_origin_allows_credentials_and_antiforgery_header()
    {
        using var configuredFactory = new WorkHubApiFactory { AllowedOrigin = "https://spa.example.test" };
        using var client = configuredFactory.CreateSecureClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/login");
        request.Headers.Add("Origin", "https://spa.example.test");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,x-workhub-csrf");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("https://spa.example.test", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains("x-workhub-csrf", response.Headers.GetValues("Access-Control-Allow-Headers").Single(), StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class WorkHubApiFactory : WebApplicationFactory<Program>
{
    public string ConnectionString { get; set; } =
        "Host=127.0.0.1;Port=1;Database=workhub_test;Username=test;Password=test";
    public string? AllowedOrigin { get; set; }

    public HttpClient CreateSecureClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = true
    });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.ClearProviders());
        // Valid-shaped configuration only; API startup and liveness must not connect to PostgreSQL.
        builder.UseSetting("ConnectionStrings:WorkHub", ConnectionString);
        if (AllowedOrigin is not null)
        {
            builder.UseSetting("Cors:AllowedOrigins:0", AllowedOrigin);
        }
    }
}
