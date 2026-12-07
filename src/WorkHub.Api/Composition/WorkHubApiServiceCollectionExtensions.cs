using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Threading.RateLimiting;
using System.Net;
using WorkHub.Persistence;
using WorkHub.Organization.Application;
using WorkHub.WorkManagement.Application;

namespace WorkHub.Api.Composition;

public static class WorkHubApiServiceCollectionExtensions
{
    public const string CorsPolicyName = "WorkHubBrowserClient";

    public static IServiceCollection AddWorkHubApi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
                if (context.ProblemDetails.Status >= StatusCodes.Status500InternalServerError)
                {
                    context.ProblemDetails.Title = "An unexpected error occurred.";
                    context.ProblemDetails.Detail = "The request could not be completed.";
                }
            };
        });
        services.AddScoped<IOrganizationUseCases, OrganizationApplicationService>();
        services.AddScoped<IWorkManagementUseCases, WorkManagementService>();
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            foreach (var proxy in configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            {
                if (!IPAddress.TryParse(proxy, out var address))
                    throw new InvalidOperationException("ForwardedHeaders:KnownProxies must contain valid IP addresses.");
                options.KnownProxies.Add(address);
            }
        });
        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddIdentityCookies();
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "__Host-WorkHub.Auth";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
            options.SlidingExpiration = true;
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
        services.AddAuthorization();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("identity-login", context => CreateAuthenticationLimiter(
                context, configuration.GetValue("Security:RateLimits:LoginPerMinute", 30)));
            options.AddPolicy("identity-register", context => CreateAuthenticationLimiter(
                context, configuration.GetValue("Security:RateLimits:RegisterPerMinute", 10)));
        });
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-WorkHub-CSRF";
            options.Cookie.Name = "__Host-WorkHub.Antiforgery";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });
        services.AddTransient<AntiforgeryValidationMiddleware>();
        services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
            .AddCheck<PostgreSqlReadinessHealthCheck>("postgresql", tags: ["ready"]);

        var allowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        ValidateOrigins(allowedOrigins);

        services.AddCors(options => options.AddPolicy(CorsPolicyName, policy =>
        {
            // An empty configured list intentionally results in no cross-origin access.
            policy.WithOrigins(allowedOrigins)
                .WithMethods("GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
                .WithHeaders("Accept", "Content-Type", "X-WorkHub-CSRF")
                .AllowCredentials();
        }));

        return services;
    }

    private static void ValidateOrigins(IEnumerable<string> origins)
    {
        foreach (var origin in origins)
        {
            if (string.IsNullOrWhiteSpace(origin)
                || origin.Contains('*')
                || !Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || uri.AbsolutePath != "/"
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment))
            {
                throw new InvalidOperationException(
                    "Each value in 'Cors:AllowedOrigins' must be one explicit HTTPS origin without a path, query, fragment, or wildcard.");
            }
        }
    }

    private static RateLimitPartition<string> CreateAuthenticationLimiter(HttpContext context, int permitsPerMinute)
    {
        var clientKey = context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown-client";
        return RateLimitPartition.GetFixedWindowLimiter(clientKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Clamp(permitsPerMinute, 1, 600),
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }
}

internal sealed class PostgreSqlReadinessHealthCheck(IPostgreSqlReadinessProbe readinessProbe) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await readinessProbe.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("PostgreSQL is unavailable.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL is unavailable.");
        }
    }
}

internal sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        logger.LogError(
            exception,
            "Unhandled exception while processing {Method} {Path}",
            httpContext.Request.Method,
            httpContext.Request.Path);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "An unexpected error occurred.",
                Detail = "The request could not be completed.",
                Instance = httpContext.Request.Path
            }
        });

        return true;
    }
}

public static class WorkHubApiApplicationBuilderExtensions
{
    public static IApplicationBuilder UseWorkHubApiMiddleware(this IApplicationBuilder app)
    {
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["X-Frame-Options"] = "DENY";
                context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                if (context.Request.Path.StartsWithSegments("/api/auth"))
                    context.Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
                if (context.Request.IsHttps)
                    context.Response.Headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
                return Task.CompletedTask;
            });
            await next();
        });
        app.UseCors(WorkHubApiServiceCollectionExtensions.CorsPolicyName);
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseMiddleware<AntiforgeryValidationMiddleware>();
        app.UseAuthorization();
        return app;
    }

    public static WebApplication MapWorkHubHealthChecks(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", CreateOptions("live"));
        app.MapHealthChecks("/health/ready", CreateOptions("ready"));
        return app;
    }

    private static HealthCheckOptions CreateOptions(string tag) => new()
    {
        Predicate = check => check.Tags.Contains(tag),
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
        },
        ResponseWriter = async (context, report) =>
        {
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new
            {
                status = report.Status.ToString().ToLowerInvariant()
            });
        }
    };
}

internal sealed class AntiforgeryValidationMiddleware(
    IAntiforgery antiforgery,
    IProblemDetailsService problemDetailsService) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate nextRequest)
    {
        if (HttpMethods.IsGet(context.Request.Method)
            || HttpMethods.IsHead(context.Request.Method)
            || HttpMethods.IsOptions(context.Request.Method)
            || HttpMethods.IsTrace(context.Request.Method))
        {
            await nextRequest(context);
            return;
        }

        if (!await antiforgery.IsRequestValidAsync(context))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails = new Microsoft.AspNetCore.Mvc.ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "A valid antiforgery token is required.",
                    Instance = context.Request.Path
                }
            });
            return;
        }

        await nextRequest(context);
    }
}
