using Dashop.Api.Options.Database;
using Dashop.Api.Persistence.Seed;
using Dashop.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Dashop.Api.Persistence;

public sealed class DatabaseInitializer(
    IConfiguration configuration,
    IOptions<DatabaseOptions> databaseOptions,
    IDbContextFactory<DashopDbContext> contexts,
    AuthService auth,
    ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString("Dashop");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:Dashop is required.");
        }

        await using var connection = await MySqlStartupConnection.OpenAsync(
            connectionString,
            logger,
            cancellationToken);
        await using (var getLock = connection.CreateCommand())
        {
            getLock.CommandText = "SELECT GET_LOCK('dashop_init', 60)";
            var granted = Convert.ToInt32(await getLock.ExecuteScalarAsync(cancellationToken) ?? 0);
            if (granted != 1)
            {
                throw new InvalidOperationException("Timed out waiting for the database initialization lock.");
            }
        }

        try
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            await db.Database.MigrateAsync(cancellationToken);

            var alreadyInitialized = await db.DatabaseInitializations
                .AnyAsync(row => row.Id == DatabaseInitialization.SeedId, cancellationToken);
            if (databaseOptions.Value.Seed && !alreadyInitialized)
            {
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                if (await IsEmptyAsync(db, cancellationToken))
                {
                    DashopSeed.Apply(db);
                    logger.LogInformation("Seeded MySQL from the compiled DASHOP seed.");
                }

                db.DatabaseInitializations.Add(new DatabaseInitialization
                {
                    Id = DatabaseInitialization.SeedId,
                    CompletedAt = UtcClock.Now(),
                });
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            await auth.EnsureSeedPasswordsHashedAsync(cancellationToken);
            logger.LogInformation(
                "MySQL ready: {Users} users, {Stations} stations, {Messages} messages",
                await db.Users.CountAsync(cancellationToken),
                await db.Stations.CountAsync(cancellationToken),
                await db.Messages.CountAsync(cancellationToken));
        }
        finally
        {
            await using var release = connection.CreateCommand();
            release.CommandText = "SELECT RELEASE_LOCK('dashop_init')";
            await release.ExecuteScalarAsync(CancellationToken.None);
        }
    }

    private static async Task<bool> IsEmptyAsync(DashopDbContext db, CancellationToken cancellationToken) =>
        !await db.Users.AnyAsync(cancellationToken)
        && !await db.Stations.AnyAsync(cancellationToken)
        && !await db.Messages.AnyAsync(cancellationToken);
}
