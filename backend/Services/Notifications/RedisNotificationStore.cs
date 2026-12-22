using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Exceptions;
using Dashop.Api.Options.Notifications;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Dashop.Api.Services.Notifications;

/// <summary>
/// Shared Redis list store for admin notifications.
/// Reuses one lazily initialized ConnectionMultiplexer for the process lifetime
/// and writes LPUSH + LTRIM atomically inside a Redis transaction.
/// </summary>
public sealed class RedisNotificationStore : INotificationStore, IDisposable
{
    private readonly NotificationOptions _options;
    private readonly ILogger<RedisNotificationStore> _logger;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private IConnectionMultiplexer? _multiplexer;
    private bool _disposed;

    public RedisNotificationStore(IOptions<NotificationOptions> options, ILogger<RedisNotificationStore> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task SaveAsync(NotificationMessage notification, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var maxItems = EnsureConfigured();
        var multiplexer = await GetConnectionAsync(cancellationToken);
        var db = multiplexer.GetDatabase();
        var payload = notification.ToKafkaJson();

        var transaction = db.CreateTransaction();
        var pushTask = transaction.ListLeftPushAsync(_options.RedisListKey, payload);
        var trimTask = transaction.ListTrimAsync(_options.RedisListKey, 0, maxItems - 1);

        var committed = await transaction.ExecuteAsync();
        if (!committed)
        {
            ObserveFaultedOrCanceled(pushTask);
            ObserveFaultedOrCanceled(trimTask);
            throw new InvalidOperationException("Redis transaction did not commit.");
        }

        var listLengthAfterPush = await pushTask;
        await trimTask;

        if (listLengthAfterPush <= 0)
        {
            throw new InvalidOperationException("Redis LPUSH did not store the notification.");
        }
    }

    public async Task<IReadOnlyList<NotificationMessage>> GetLatestAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_options.Enabled
            || string.IsNullOrWhiteSpace(_options.RedisConnectionString)
            || string.IsNullOrWhiteSpace(_options.RedisListKey))
        {
            throw new ApiException(StatusCodes.Status503ServiceUnavailable, "Notifications are unavailable.");
        }

        var maxItems = _options.MaxStoredNotifications > 0 ? _options.MaxStoredNotifications : 20;

        try
        {
            var multiplexer = await GetConnectionAsync(cancellationToken);
            var db = multiplexer.GetDatabase();
            var values = await db.ListRangeAsync(_options.RedisListKey, 0, maxItems - 1);

            if (values.Length == 0)
            {
                return [];
            }

            var notifications = new List<NotificationMessage>(values.Length);
            foreach (var value in values)
            {
                if (NotificationMessage.TryParseKafkaJson(value.ToString(), out var notification) && notification != null)
                {
                    notifications.Add(notification);
                }
                else
                {
                    _logger.LogWarning("Skipping malformed notification entry stored in Redis key {RedisKey}", _options.RedisListKey);
                }
            }

            return notifications;
        }
        catch (ApiException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read notifications from Redis key {RedisKey}", _options.RedisListKey);
            throw new ApiException(StatusCodes.Status503ServiceUnavailable, "Notifications are unavailable.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _multiplexer?.Dispose();
        _multiplexer = null;
        _connectLock.Dispose();
    }

    private int EnsureConfigured()
    {
        if (!_options.Enabled
            || string.IsNullOrWhiteSpace(_options.RedisConnectionString)
            || string.IsNullOrWhiteSpace(_options.RedisListKey))
        {
            throw new InvalidOperationException("Redis notification storage is not configured.");
        }

        return _options.MaxStoredNotifications > 0 ? _options.MaxStoredNotifications : 20;
    }

    private async Task<IConnectionMultiplexer> GetConnectionAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var existing = Volatile.Read(ref _multiplexer);
        if (existing != null)
        {
            return existing;
        }

        await _connectLock.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_multiplexer != null)
            {
                return _multiplexer;
            }

            var config = ConfigurationOptions.Parse(_options.RedisConnectionString);
            config.AbortOnConnectFail = false;
            config.ConnectTimeout = 5000;
            config.SyncTimeout = 5000;
            config.AsyncTimeout = 5000;

            var connection = await ConnectionMultiplexer.ConnectAsync(config);
            Volatile.Write(ref _multiplexer, connection);
            return connection;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private static void ObserveFaultedOrCanceled(Task task)
    {
        _ = task.ContinueWith(
            static t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
