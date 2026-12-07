using Microsoft.Extensions.DependencyInjection;

namespace WorkHub.Background;

public static class DependencyInjection
{
    /// <summary>Registers the background logical host in the current process.</summary>
    public static IServiceCollection AddWorkHubBackground(this IServiceCollection services)
    {
        services.AddHostedService<WorkHubBackgroundService>();
        return services;
    }
}
