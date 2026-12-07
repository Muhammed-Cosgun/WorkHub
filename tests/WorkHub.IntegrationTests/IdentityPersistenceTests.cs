using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Data.Common;
using Testcontainers.PostgreSql;
using DotNet.Testcontainers.Builders;
using WorkHub.Persistence;
using WorkHub.Persistence.Identity;
using Xunit;

namespace WorkHub.IntegrationTests;

public sealed class IdentityPersistenceTests(PostgresIdentityFixture fixture) : IClassFixture<PostgresIdentityFixture>
{
    [RequiresDockerFact]
    public async Task Identity_migration_persists_guid_users_display_names_and_unique_email_policy()
    {
        using var scope = fixture.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<WorkHubIdentityUser>>();
        var dbContext = scope.ServiceProvider.GetRequiredService<WorkHubDbContext>();
        var email = $"persist-{Guid.NewGuid():N}@example.test";
        var user = new WorkHubIdentityUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DisplayName = "Persisted Profile",
            LockoutEnabled = true
        };

        var weakPasswordResult = await userManager.CreateAsync(user, "weak");
        var createResult = await userManager.CreateAsync(user, "ValidPassword!234");
        var duplicate = new WorkHubIdentityUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DisplayName = "Duplicate Profile",
            LockoutEnabled = true
        };
        var duplicateResult = await userManager.CreateAsync(duplicate, "ValidPassword!234");
        var persisted = await userManager.FindByIdAsync(user.Id.ToString());
        var appliedMigrations = await dbContext.Database.GetAppliedMigrationsAsync();
        await dbContext.Database.OpenConnectionAsync();
        var connection = dbContext.Database.GetDbConnection();
        var tableNames = await ReadColumnAsync(connection, """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = 'public' AND table_type = 'BASE TABLE' AND table_name LIKE 'AspNet%'
            """);
        var userIndexes = await ReadColumnAsync(connection, """
            SELECT indexdef
            FROM pg_indexes
            WHERE schemaname = 'public' AND tablename = 'AspNetUsers'
            """);

        Assert.False(weakPasswordResult.Succeeded);
        Assert.True(createResult.Succeeded, string.Join("; ", createResult.Errors.Select(error => error.Description)));
        Assert.False(duplicateResult.Succeeded);
        Assert.NotNull(persisted);
        Assert.Equal(user.Id, persisted.Id);
        Assert.Equal("Persisted Profile", persisted.DisplayName);
        Assert.Contains(appliedMigrations, migration => migration.Contains("IdentityInitial", StringComparison.Ordinal));
        Assert.Equal(
            new[] { "AspNetRoleClaims", "AspNetRoles", "AspNetUserClaims", "AspNetUserLogins", "AspNetUserRoles", "AspNetUserTokens", "AspNetUsers" },
            tableNames.Order(StringComparer.Ordinal).ToArray());
        Assert.Contains(userIndexes, index =>
            index.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)
            && index.Contains("NormalizedEmail", StringComparison.Ordinal));
        Assert.Contains(userIndexes, index =>
            index.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)
            && index.Contains("NormalizedUserName", StringComparison.Ordinal));
    }

    private static async Task<IReadOnlyList<string>> ReadColumnAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}

public sealed class PostgresIdentityFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _postgres;
    private ServiceProvider? _services;
    public IServiceProvider Services => _services ?? throw new InvalidOperationException("PostgreSQL test services were not initialized.");

    public async Task InitializeAsync()
    {
        _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
        await _postgres.StartAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:WorkHub"] = _postgres.GetConnectionString()
            })
            .Build();
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddLogging();
        serviceCollection.AddWorkHubPersistence(configuration, isDevelopment: false);
        _services = serviceCollection.BuildServiceProvider();

        using var scope = _services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<WorkHubDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }
    }
}
