using Dashop.Api.Persistence;
using Dashop.Api.Services.Auth;
using Dashop.Api.Services.Messages;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Testcontainers.MySql;

namespace Dashop.Api.Tests;

public static class MySqlTestDatabase
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static MySqlContainer? _container;

    public static async Task<(string ConnectionString, string Database)> CreateDatabaseAsync()
    {
        await EnsureStartedAsync();
        var database = "d" + Guid.NewGuid().ToString("N");
        await using var connection = new MySqlConnection(_container!.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"CREATE DATABASE `{database}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci";
        await command.ExecuteNonQueryAsync();

        var builder = new MySqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = database,
        };
        return (builder.ConnectionString, database);
    }

    public static async Task DropDatabaseAsync(string database)
    {
        if (_container is null || string.IsNullOrWhiteSpace(database))
        {
            return;
        }

        await using var connection = new MySqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP DATABASE IF EXISTS `{database}`";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task EnsureStartedAsync()
    {
        if (_container is not null)
        {
            return;
        }

        await Gate.WaitAsync();
        try
        {
            if (_container is not null)
            {
                return;
            }

            var container = new MySqlBuilder("mysql:8.4")
                .WithUsername("root")
                .WithPassword("dashop-test")
                .Build();
            await container.StartAsync();
            _container = container;
        }
        finally
        {
            Gate.Release();
        }
    }
}

public sealed class TestContextFactory(string connectionString) : IDbContextFactory<DashopDbContext>
{
    private readonly DbContextOptions<DashopDbContext> _options = DashopDbContext.CreateOptions(connectionString);

    public DashopDbContext CreateDbContext() => new(_options);
}

public sealed class ServiceDb : IAsyncLifetime
{
    private string _database = "";

    public IDbContextFactory<DashopDbContext> Factory { get; private set; } = null!;

    public PasswordService Passwords { get; } = new();

    public MessagesService Messages { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var (connectionString, database) = await MySqlTestDatabase.CreateDatabaseAsync();
        _database = database;
        Factory = new TestContextFactory(connectionString);
        await using var db = Factory.CreateDbContext();
        await db.Database.MigrateAsync();
        Messages = new MessagesService(Factory);
    }

    public Task DisposeAsync() => MySqlTestDatabase.DropDatabaseAsync(_database);

    public DashopDbContext Open() => Factory.CreateDbContext();
}
