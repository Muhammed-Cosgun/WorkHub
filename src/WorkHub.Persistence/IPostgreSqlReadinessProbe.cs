namespace WorkHub.Persistence;

/// <summary>Exposes database connectivity without exposing the persistence context to host health checks.</summary>
public interface IPostgreSqlReadinessProbe
{
    Task<bool> CanConnectAsync(CancellationToken cancellationToken);
}

internal sealed class PostgreSqlReadinessProbe(WorkHubDbContext dbContext) : IPostgreSqlReadinessProbe
{
    public Task<bool> CanConnectAsync(CancellationToken cancellationToken) =>
        dbContext.Database.CanConnectAsync(cancellationToken);
}
