using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using WorkHub.Persistence;

namespace WorkHub.Api.FunctionalTests;

public sealed class IdentityApiTests(IdentityApiFixture fixture) : IClassFixture<IdentityApiFixture>
{
    [RequiresDockerFact]
    public async Task Register_creates_a_user_and_duplicate_email_is_rejected_without_exposing_existence()
    {
        using var client = fixture.Factory.CreateSecureClient();
        var email = NewEmail();

        var first = await RegisterAsync(client, email, "Valid Password", "ValidPassword!234");
        var duplicate = await RegisterAsync(client, email, "Another Name", "ValidPassword!234");
        var duplicateBody = await duplicate.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal("application/problem+json", duplicate.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.DoesNotContain("already", duplicateBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("exists", duplicateBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PasswordHash", duplicateBody, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresDockerFact]
    public async Task Register_rejects_passwords_that_do_not_meet_identity_policy()
    {
        using var client = fixture.Factory.CreateSecureClient();
        var response = await RegisterAsync(client, NewEmail(), "Weak Password", "weak");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [RequiresDockerFact]
    public async Task Repeated_failed_login_attempts_lock_the_account_and_keep_a_generic_response()
    {
        using var client = fixture.Factory.CreateSecureClient();
        var email = NewEmail();
        await RegisterAsync(client, email, "Locked User", "ValidPassword!234");

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var response = await PostWithAntiforgeryAsync(client, "/api/auth/login", new
            {
                Email = email,
                Password = "WrongPassword!234"
            });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var lockedLogin = await PostWithAntiforgeryAsync(client, "/api/auth/login", new
        {
            Email = email,
            Password = "ValidPassword!234"
        });
        var body = await lockedLogin.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, lockedLogin.StatusCode);
        Assert.Contains("Email or password is incorrect", body);
        Assert.DoesNotContain("locked", body, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresDockerFact]
    public async Task Login_creates_secure_http_only_cookie_and_wrong_password_is_generic()
    {
        using var client = fixture.Factory.CreateSecureClient();
        var email = NewEmail();
        await RegisterAsync(client, email, "Cookie User", "ValidPassword!234");

        using var badLogin = await PostWithAntiforgeryAsync(client, "/api/auth/login", new
        {
            Email = email,
            Password = "WrongPassword!234"
        });
        using var goodLogin = await PostWithAntiforgeryAsync(client, "/api/auth/login", new
        {
            Email = email,
            Password = "ValidPassword!234"
        });
        var cookieHeaders = goodLogin.Headers.GetValues("Set-Cookie").ToArray();

        Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);
        Assert.Contains("Email or password is incorrect", await badLogin.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, goodLogin.StatusCode);
        var authCookie = Assert.Single(cookieHeaders, header => header.StartsWith("__Host-WorkHub.Auth=", StringComparison.Ordinal));
        Assert.Contains("httponly", authCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", authCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", authCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", authCookie, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresDockerFact]
    public async Task Current_user_requires_authentication_and_returns_only_public_profile_fields()
    {
        using var anonymousClient = fixture.Factory.CreateSecureClient();
        using var anonymousResponse = await anonymousClient.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var client = fixture.Factory.CreateSecureClient();
        var email = NewEmail();
        await RegisterAsync(client, email, "Visible Name", "ValidPassword!234");
        using var login = await PostWithAntiforgeryAsync(client, "/api/auth/login", new
        {
            Email = email,
            Password = "ValidPassword!234"
        });
        using var response = await client.GetAsync("/api/auth/me");
        var content = await response.Content.ReadAsStringAsync();
        using var body = JsonDocument.Parse(content);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(email, body.RootElement.GetProperty("email").GetString());
        Assert.Equal("Visible Name", body.RootElement.GetProperty("displayName").GetString());
        Assert.True(Guid.TryParse(body.RootElement.GetProperty("userId").GetString(), out _));
        Assert.DoesNotContain("password", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("securityStamp", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordHash", content, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresDockerFact]
    public async Task Logout_requires_antiforgery_and_invalidates_the_session()
    {
        using var client = fixture.Factory.CreateSecureClient();
        var email = NewEmail();
        await RegisterAsync(client, email, "Logout User", "ValidPassword!234");
        using var login = await PostWithAntiforgeryAsync(client, "/api/auth/login", new
        {
            Email = email,
            Password = "ValidPassword!234"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        using var missingToken = await client.PostAsync("/api/auth/logout", null);
        using var logout = await PostWithAntiforgeryAsync(client, "/api/auth/logout", new { });
        using var currentUser = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, currentUser.StatusCode);
    }

    [RequiresDockerFact]
    public async Task Register_and_login_reject_requests_without_antiforgery_token()
    {
        using var client = fixture.Factory.CreateSecureClient();
        var email = NewEmail();
        using var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            Email = email,
            DisplayName = "No CSRF",
            Password = "ValidPassword!234"
        });
        using var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            Email = email,
            Password = "ValidPassword!234"
        });

        Assert.Equal(HttpStatusCode.BadRequest, register.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, login.StatusCode);
    }

    [RequiresDockerFact]
    public async Task Antiforgery_endpoint_sets_secure_cookie_and_uncacheable_token()
    {
        using var client = fixture.Factory.CreateSecureClient();
        using var response = await client.GetAsync("/api/auth/antiforgery");
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("__Host-WorkHub.Antiforgery=", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store, no-cache, max-age=0", response.Headers.CacheControl?.ToString());
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresDockerFact]
    public async Task Configured_spa_origin_receives_credentialed_csrf_header_permission()
    {
        using var client = fixture.Factory.CreateSecureClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/login");
        request.Headers.Add("Origin", IdentityApiFixture.SpaOrigin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,x-workhub-csrf");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(IdentityApiFixture.SpaOrigin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains("x-workhub-csrf", response.Headers.GetValues("Access-Control-Allow-Headers").Single(), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<HttpResponseMessage> RegisterAsync(
        HttpClient client,
        string email,
        string displayName,
        string password)
    {
        return await PostWithAntiforgeryAsync(client, "/api/auth/register", new { Email = email, DisplayName = displayName, Password = password });
    }

    private static async Task<HttpResponseMessage> PostWithAntiforgeryAsync(HttpClient client, string path, object payload)
    {
        using var tokenResponse = await client.GetAsync("/api/auth/antiforgery");
        tokenResponse.EnsureSuccessStatusCode();
        using var tokenBody = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("X-WorkHub-CSRF", tokenBody.RootElement.GetProperty("requestToken").GetString());
        return await client.SendAsync(request);
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.test";
}

public sealed class IdentityApiFixture : IAsyncLifetime
{
    public const string SpaOrigin = "https://spa.example.test";
    private PostgreSqlContainer? _postgres;

    public WorkHubApiFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
        await _postgres.StartAsync();
        Factory = new WorkHubApiFactory
        {
            ConnectionString = _postgres.GetConnectionString(),
            AllowedOrigin = SpaOrigin
        };
        using var client = Factory.CreateSecureClient();
        using var scope = Factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<WorkHubDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }
    }
}

