using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Validation.Persistence;
using Xunit;

namespace Validation.Postgres.IntegrationTests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("validation")
        .WithUsername("validation")
        .WithPassword("validation")
        .Build();

    public async Task InitializeAsync() => await _postgres.StartAsync();
    public async Task DisposeAsync() => await _postgres.DisposeAsync();
    public string ConnectionString => _postgres.GetConnectionString();

    public ValidationDbContext CreateContext(bool pooling = true)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Pooling = pooling }.ConnectionString;
        var options = new DbContextOptionsBuilder<ValidationDbContext>().UseNpgsql(connectionString).Options;
        return new ValidationDbContext(options);
    }

    public async Task ResetAsync()
    {
        await using var db = CreateContext();
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();
    }
}

[CollectionDefinition("PostgreSQL integration tests", DisableParallelization = true)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "PostgreSQL integration tests";
}
