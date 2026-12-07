using Microsoft.Extensions.Hosting;

namespace WorkHub.Background;

/// <summary>
/// Hosted-service placeholder. Outbox polling and publishing are intentionally not implemented.
/// </summary>
internal sealed class WorkHubBackgroundService : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
}
