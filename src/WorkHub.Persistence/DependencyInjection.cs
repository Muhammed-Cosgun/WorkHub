using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using WorkHub.Identity.Application;
using WorkHub.Persistence.Identity;
using WorkHub.Organization.Application;
using WorkHub.Persistence.Organization;
using WorkHub.WorkManagement.Application;
using WorkHub.Persistence.WorkManagement;

namespace WorkHub.Persistence;

public static class DependencyInjection
{
    /// <summary>Registers the single scoped WorkHub persistence context.</summary>
    public static IServiceCollection AddWorkHubPersistence(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("WorkHub");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Required configuration 'ConnectionStrings:WorkHub' is missing or blank. " +
                "Provide it using the ConnectionStrings__WorkHub environment variable or application configuration.");
        }

        services.AddDbContext<WorkHubDbContext>(options =>
        {
            options.UseNpgsql(connectionString);
            options.EnableDetailedErrors(isDevelopment);
        });

        services.AddIdentityCore<WorkHubIdentityUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.SignIn.RequireConfirmedEmail = false;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Password.RequiredLength = IdentityPasswordPolicy.RequiredLength;
                options.Password.RequiredUniqueChars = IdentityPasswordPolicy.RequiredUniqueCharacters;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
            })
            .AddSignInManager()
            .AddEntityFrameworkStores<WorkHubDbContext>();

        services.AddScoped<IIdentityAccountService, IdentityAccountService>();
        services.AddScoped<EfOrganizationStore>();
        services.AddScoped<IOrganizationStore>(provider => provider.GetRequiredService<EfOrganizationStore>());
        services.AddScoped<IOrganizationMembershipQueries>(provider => provider.GetRequiredService<EfOrganizationStore>());
        services.AddScoped<IWorkManagementStore, EfWorkManagementStore>();

        services.AddScoped<IPostgreSqlReadinessProbe, PostgreSqlReadinessProbe>();

        return services;
    }
}
