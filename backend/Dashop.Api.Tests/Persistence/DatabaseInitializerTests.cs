using Dashop.Api.Options.Auth;
using Dashop.Api.Options.Database;
using Dashop.Api.Persistence;
using Dashop.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dashop.Api.Tests.Persistence;

public sealed class DatabaseInitializerTests : IAsyncLifetime
{
    private readonly ServiceDb _db = new();

    public Task InitializeAsync() => _db.InitializeAsync();

    public Task DisposeAsync() => _db.DisposeAsync();

    [Fact]
    public async Task Initialize_SeedsOnce_AndDoesNotResetLaterEdits()
    {
        var initializer = CreateInitializer();
        await initializer.InitializeAsync(CancellationToken.None);

        await using (var db = _db.Open())
        {
            Assert.Equal(3, await db.Users.CountAsync());
            Assert.Equal(150, await db.Stations.CountAsync());
            Assert.Equal(3, await db.Messages.CountAsync());

            var admin = await db.Users.Include(user => user.Roles).SingleAsync(user => user.Id == "u-admin-001");
            Assert.Equal(
                "AQAAAAIAAYagAAAAEOk8oS+3bRsMD+AlDs5wF3kpCG0k8WjimXQT8uODyFb2gkUjsLX3ED7koaEoO5PX2w==",
                admin.PasswordHash);
            Assert.Equal(["Admin", "Operator"], admin.Roles.OrderBy(role => role.SortOrder).Select(role => role.RoleName));

            var station = await db.Stations.SingleAsync(item => item.Id == "s-001");
            Assert.Equal("00:1A:2B:3C:4D:5E", station.Mac);
            Assert.Equal("Blocked", station.Status);
            Assert.Null(station.ReleasedUntil);

            var message = await db.Messages.SingleAsync(item => item.Id == "m-seed-001");
            Assert.Equal(new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), message.CreatedAt);
            Assert.Equal(DateTimeKind.Utc, message.CreatedAt.Kind);

            admin.Username = "ada-edited";
            await db.SaveChangesAsync();
        }

        await initializer.InitializeAsync(CancellationToken.None);

        await using var after = _db.Open();
        Assert.Equal(3, await after.Users.CountAsync());
        Assert.Equal("ada-edited", await after.Users.Where(user => user.Id == "u-admin-001").Select(user => user.Username).SingleAsync());
        Assert.Equal(1, await after.DatabaseInitializations.CountAsync());
    }

    [Fact]
    public async Task Initialize_AfterAllRowsDeleted_DoesNotSeedAgain()
    {
        var initializer = CreateInitializer();
        await initializer.InitializeAsync(CancellationToken.None);

        await using (var db = _db.Open())
        {
            await db.Messages.ExecuteDeleteAsync();
            await db.Stations.ExecuteDeleteAsync();
            await db.UserRoles.ExecuteDeleteAsync();
            await db.UserSegments.ExecuteDeleteAsync();
            await db.Users.ExecuteDeleteAsync();
        }

        await initializer.InitializeAsync(CancellationToken.None);

        await using var after = _db.Open();
        Assert.Equal(0, await after.Users.CountAsync());
        Assert.Equal(0, await after.Stations.CountAsync());
        Assert.Equal(0, await after.Messages.CountAsync());
        Assert.False(await after.Users.AnyAsync(user => user.Id == "u-admin-001"));
        var marker = await after.DatabaseInitializations.SingleAsync();
        Assert.Equal(DatabaseInitialization.SeedId, marker.Id);
        Assert.Equal(DateTimeKind.Utc, marker.CompletedAt.Kind);
    }

    [Fact]
    public async Task Initialize_ParallelCalls_SeedOnce()
    {
        var (connectionString, database) = await MySqlTestDatabase.CreateDatabaseAsync();
        try
        {
            var factory = new TestContextFactory(connectionString);
            await using (var db = factory.CreateDbContext())
            {
                await db.Database.MigrateAsync();
            }

            var initializer = CreateInitializer(connectionString, factory);
            await Task.WhenAll(
                initializer.InitializeAsync(CancellationToken.None),
                initializer.InitializeAsync(CancellationToken.None));

            await using var check = factory.CreateDbContext();
            Assert.Equal(3, await check.Users.CountAsync());
            Assert.Equal(150, await check.Stations.CountAsync());
            Assert.Equal(3, await check.Messages.CountAsync());
            Assert.Equal(1, await check.DatabaseInitializations.CountAsync());
        }
        finally
        {
            await MySqlTestDatabase.DropDatabaseAsync(database);
        }
    }

    private DatabaseInitializer CreateInitializer() =>
        CreateInitializer(ConnectionString(_db), _db.Factory);

    private static DatabaseInitializer CreateInitializer(string connectionString, IDbContextFactory<DashopDbContext> factory)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Dashop"] = connectionString,
            })
            .Build();
        var auth = new AuthService(factory, new PasswordService(), Microsoft.Extensions.Options.Options.Create(new JwtOptions
        {
            Issuer = "Dashop",
            Audience = "Dashop.App",
            Key = new string('k', 32),
            ExpiresMinutes = 60,
        }));
        return new DatabaseInitializer(
            configuration,
            Microsoft.Extensions.Options.Options.Create(new DatabaseOptions { Seed = true }),
            factory,
            auth,
            NullLogger<DatabaseInitializer>.Instance);
    }

    private static string ConnectionString(ServiceDb db)
    {
        using var context = db.Open();
        return context.Database.GetConnectionString()
            ?? throw new InvalidOperationException("The test database has no connection string.");
    }
}
