using Dashop.Api.Middleware;
using Dashop.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Dashop.Api.Hubs.Notifications;

/// <summary>
/// Fallback for a missed Redis revocation. One query for the sockets on this process.
/// </summary>
public sealed class NotificationConnectionValidator(
    IDbContextFactory<DashopDbContext> contexts,
    NotificationConnectionRegistry registry,
    ILogger<NotificationConnectionValidator> logger)
{
    public async Task ValidateOnceAsync(CancellationToken cancellationToken)
    {
        var ids = registry.UserIds();
        if (ids.Count == 0)
        {
            return;
        }

        List<UserRoles> rows;
        try
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            var users = await db.Users
                .AsNoTracking()
                .Include(user => user.Roles)
                .Where(user => ids.Contains(user.Id))
                .ToListAsync(cancellationToken);
            rows = users
                .Select(user => new UserRoles(user.Id, user.Roles.Select(role => role.RoleName).ToList()))
                .ToList();
        }
        catch (Exception ex) when (DatabaseAvailability.IsUnavailable(ex))
        {
            logger.LogWarning(ex, "Skipped the notification connection check because MySQL is unavailable.");
            return;
        }

        var byId = rows.ToDictionary(row => row.Id, StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var row) || !NotificationAccess.Allows(row.Roles))
            {
                registry.Abort(id);
            }
        }
    }

    private sealed record UserRoles(string Id, List<string> Roles);
}
