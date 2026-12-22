using System.Reflection;
using Dashop.Api.Persistence;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace Dashop.Api.Tests.Persistence;

public sealed class MySqlStartupConnectionTests
{
    [Fact]
    public async Task Connect_SucceedsOnFirstAttempt()
    {
        var calls = 0;
        var value = await MySqlStartupConnection.ConnectAsync(
            _ =>
            {
                calls++;
                return Task.FromResult(7);
            },
            TimeSpan.FromMilliseconds(1),
            TimeSpan.FromSeconds(1),
            new ListLogger(),
            CancellationToken.None,
            (_, _) => throw new InvalidOperationException("Should not retry."));

        Assert.Equal(7, value);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Connect_RetriesTransientFailure_ThenSucceeds()
    {
        var calls = 0;
        var logger = new ListLogger();
        var value = await MySqlStartupConnection.ConnectAsync(
            _ =>
            {
                calls++;
                if (calls < 3)
                {
                    throw Create(MySqlErrorCode.UnableToConnectToHost, "Unable to connect to any of the specified MySQL hosts.");
                }

                return Task.FromResult("open");
            },
            TimeSpan.FromMilliseconds(1),
            TimeSpan.FromSeconds(5),
            logger,
            CancellationToken.None,
            (_, _) => Task.CompletedTask);

        Assert.Equal("open", value);
        Assert.Equal(3, calls);
        Assert.Contains(logger.Warnings, message => message.Contains("attempt 1", StringComparison.Ordinal));
        Assert.Contains(logger.Warnings, message => message.Contains("attempt 2", StringComparison.Ordinal));
        Assert.Contains(logger.Information, message => message.Contains("after 3 attempts", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Connect_DoesNotRetryAccessDenied()
    {
        var calls = 0;
        var exception = await Assert.ThrowsAsync<MySqlException>(() => MySqlStartupConnection.ConnectAsync<int>(
            _ =>
            {
                calls++;
                throw Create(MySqlErrorCode.AccessDenied, "Access denied for user.");
            },
            TimeSpan.FromMilliseconds(1),
            TimeSpan.FromSeconds(5),
            new ListLogger(),
            CancellationToken.None,
            (_, _) => throw new InvalidOperationException("Should not retry.")));

        Assert.Equal(MySqlErrorCode.AccessDenied, exception.ErrorCode);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Connect_DoesNotRetryMigrationFailure()
    {
        var calls = 0;
        var exception = await Assert.ThrowsAsync<MySqlException>(() => MySqlStartupConnection.ConnectAsync<int>(
            _ =>
            {
                calls++;
                throw Create(MySqlErrorCode.ParseError, "SQL syntax error.");
            },
            TimeSpan.FromMilliseconds(1),
            TimeSpan.FromSeconds(5),
            new ListLogger(),
            CancellationToken.None,
            (_, _) => throw new InvalidOperationException("Should not retry.")));

        Assert.Equal(MySqlErrorCode.ParseError, exception.ErrorCode);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Connect_StopsAtTimeout()
    {
        long clock = 0;
        var calls = 0;
        var logger = new ListLogger();
        var exception = await Assert.ThrowsAsync<MySqlException>(() => MySqlStartupConnection.ConnectAsync<int>(
            _ =>
            {
                calls++;
                clock += 40;
                throw Create(MySqlErrorCode.UnableToConnectToHost, "Unable to connect.");
            },
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromMilliseconds(100),
            logger,
            CancellationToken.None,
            (_, _) => Task.CompletedTask,
            () => clock));

        Assert.Equal(MySqlErrorCode.UnableToConnectToHost, exception.ErrorCode);
        Assert.Equal(3, calls);
        Assert.Contains(logger.Errors, message => message.Contains("failed after", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Connect_RespectsCancellationDuringDelay()
    {
        using var cts = new CancellationTokenSource();
        var calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MySqlStartupConnection.ConnectAsync<int>(
            _ =>
            {
                calls++;
                throw Create(MySqlErrorCode.ServerShutdown, "Server shutdown in progress.");
            },
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMinutes(1),
            new ListLogger(),
            cts.Token,
            (_, _) =>
            {
                cts.Cancel();
                return Task.FromCanceled(cts.Token);
            }));

        Assert.Equal(1, calls);
    }

    private static MySqlException Create(MySqlErrorCode code, string message)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var ctor in typeof(MySqlException).GetConstructors(flags))
        {
            var parameters = ctor.GetParameters();
            if (parameters.Length >= 2
                && parameters[0].ParameterType == typeof(MySqlErrorCode)
                && parameters[1].ParameterType == typeof(string))
            {
                var args = new object?[parameters.Length];
                args[0] = code;
                args[1] = message;
                return (MySqlException)ctor.Invoke(args);
            }
        }

        var available = string.Join(
            " | ",
            typeof(MySqlException).GetConstructors(flags).Select(ctor => ctor.ToString()));
        throw new InvalidOperationException(available);
    }

    private sealed class ListLogger : ILogger
    {
        public List<string> Information { get; } = [];

        public List<string> Warnings { get; } = [];

        public List<string> Errors { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(message);
            }
            else if (logLevel == LogLevel.Error)
            {
                Errors.Add(message);
            }
            else if (logLevel == LogLevel.Information)
            {
                Information.Add(message);
            }
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
