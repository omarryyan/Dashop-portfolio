using Dashop.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Dashop.Api.Hubs.Notifications;

public sealed class NotificationAccess(IDbContextFactory<DashopDbContext> contexts)
{
    public static bool Allows(IEnumerable<string> roles) =>
        roles.Any(role => role is "Admin" or "Operator" or "Viewer");

    public async Task<bool> AllowsAsync(string userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var roles = await db.UserRoles
            .AsNoTracking()
            .Where(role => role.UserId == userId)
            .Select(role => role.RoleName)
            .ToListAsync(cancellationToken);
        if (roles.Count > 0)
        {
            return Allows(roles);
        }

        var exists = await db.Users
            .AsNoTracking()
            .AnyAsync(user => user.Id == userId, cancellationToken);
        return exists && Allows(roles);
    }
}
