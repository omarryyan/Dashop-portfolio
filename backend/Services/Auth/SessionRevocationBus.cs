using Dashop.Api.Hubs.Notifications;
using StackExchange.Redis;

namespace Dashop.Api.Services.Auth;

/// <summary>
/// Tells every API replica to abort sockets for one deleted user.
/// An empty Redis connection string only aborts sockets in this process.
/// </summary>
public sealed class SessionRevocationBus : IHostedService, IDisposable
{
    public const string ChannelName = "dashop:session-revoked";

    private readonly string? _connectionString;
    private readonly NotificationConnectionRegistry _registry;
    private readonly ILogger<SessionRevocationBus> _logger;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private IConnectionMultiplexer? _multiplexer;
    private bool _disposed;

    public SessionRevocationBus(
        IConfiguration configuration,
        NotificationConnectionRegistry registry,
        ILogger<SessionRevocationBus> logger)
    {
        _connectionString = configuration["Notifications:RedisConnectionString"];
        _registry = registry;
        _logger = logger;
    }

    public async Task PublishAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_connectionString) || string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        try
        {
            var subscriber = (await ConnectAsync(cancellationToken)).GetSubscriber();
            await subscriber.PublishAsync(RedisChannel.Literal(ChannelName), userId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not publish session revocation for user {UserId}.", userId);
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            return;
        }

        try
        {
            var subscriber = (await ConnectAsync(cancellationToken)).GetSubscriber();
            await subscriber.SubscribeAsync(RedisChannel.Literal(ChannelName), (_, value) =>
            {
                var userId = value.ToString();
                if (!string.IsNullOrWhiteSpace(userId))
                {
                    _registry.Abort(userId);
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not subscribe to session revocation.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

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

    private async Task<IConnectionMultiplexer> ConnectAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var existing = Volatile.Read(ref _multiplexer);
        if (existing is not null)
        {
            return existing;
        }

        await _connectLock.WaitAsync(cancellationToken);
        try
        {
            if (_multiplexer is not null)
            {
                return _multiplexer;
            }

            var config = ConfigurationOptions.Parse(_connectionString!);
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
}
