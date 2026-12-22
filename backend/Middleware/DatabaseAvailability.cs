using MySqlConnector;

namespace Dashop.Api.Middleware;

internal static class DatabaseAvailability
{
    public static bool IsUnavailable(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is MySqlException mysql
                && (mysql.IsTransient || mysql.ErrorCode is MySqlErrorCode.UnableToConnectToHost
                    or MySqlErrorCode.ServerShutdown
                    or MySqlErrorCode.ConnectionCountError
                    or MySqlErrorCode.AbortingConnection))
            {
                return true;
            }
        }

        return false;
    }
}
