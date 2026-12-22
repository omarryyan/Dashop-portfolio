using Dashop.Api.Exceptions;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace Dashop.Api.Persistence;

internal static class DuplicateKey
{
    public static async Task SaveAsync(DashopDbContext db, CancellationToken cancellationToken = default)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (TryMap(ex, out var message))
        {
            throw new ApiException(StatusCodes.Status409Conflict, message);
        }
    }

    private static bool TryMap(DbUpdateException exception, out string message)
    {
        message = string.Empty;
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is not MySqlException mysql || mysql.ErrorCode != MySqlErrorCode.DuplicateKeyEntry)
            {
                continue;
            }

            message = mysql.Message.Contains("ux_users_email", StringComparison.OrdinalIgnoreCase)
                ? "Email is already in use."
                : "Username is already in use.";
            return true;
        }

        return false;
    }
}
