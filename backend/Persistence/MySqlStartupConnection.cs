using MySqlConnector;

namespace Dashop.Api.Persistence;

internal static class MySqlStartupConnection
{
    internal static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    internal static readonly TimeSpan RetryTimeout = TimeSpan.FromSeconds(60);

    public static Task<MySqlConnection> OpenAsync(
        string connectionString,
        ILogger logger,
        CancellationToken cancellationToken) =>
        ConnectAsync(
            async ct =>
            {
                var connection = new MySqlConnection(connectionString);
                try
                {
                    await connection.OpenAsync(ct);
                    await using var ping = connection.CreateCommand();
                    ping.CommandText = "SELECT 1";
                    await ping.ExecuteScalarAsync(ct);
                    return connection;
                }
                catch
                {
                    await connection.DisposeAsync();
                    throw;
                }
            },
            RetryInterval,
            RetryTimeout,
            logger,
            cancellationToken);

    internal static async Task<T> ConnectAsync<T>(
        Func<CancellationToken, Task<T>> connect,
        TimeSpan retryInterval,
        TimeSpan retryTimeout,
        ILogger logger,
        CancellationToken cancellationToken,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<long>? nowMilliseconds = null)
    {
        delay ??= Task.Delay;
        nowMilliseconds ??= () => Environment.TickCount64;
        var started = nowMilliseconds();
        var timeoutMs = (long)retryTimeout.TotalMilliseconds;
        var attempt = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            attempt++;
            try
            {
                var connection = await connect(cancellationToken);
                if (attempt > 1)
                {
                    logger.LogInformation("Connected to MySQL after {Attempt} attempts.", attempt);
                }

                return connection;
            }
            catch (Exception ex) when (IsRetryable(ex))
            {
                var elapsed = nowMilliseconds() - started;
                if (elapsed >= timeoutMs)
                {
                    logger.LogError(
                        ex,
                        "MySQL connection failed after {Attempt} attempts and {TimeoutSeconds} seconds.",
                        attempt,
                        retryTimeout.TotalSeconds);
                    throw;
                }

                logger.LogWarning(
                    "MySQL is not accepting connections (attempt {Attempt}): {Error} Retrying in {DelaySeconds} seconds.",
                    attempt,
                    ex.Message,
                    retryInterval.TotalSeconds);
                await delay(retryInterval, cancellationToken);
            }
        }
    }

    internal static bool IsRetryable(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException)
            {
                return false;
            }

            if (current is MySqlException mysql
                && (mysql.IsTransient
                    || mysql.ErrorCode is MySqlErrorCode.UnableToConnectToHost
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
