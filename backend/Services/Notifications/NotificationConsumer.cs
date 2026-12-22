using Confluent.Kafka;
using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Options.Notifications;
using Microsoft.Extensions.Options;

namespace Dashop.Api.Services.Notifications;

/// <summary>
/// Consumes admin notifications from Kafka and stores them in Redis.
/// Delivery is at-least-once: offsets are committed manually only after a valid
/// notification is stored in Redis. If the process stops or an offset commit fails
/// after Redis accepts the write, the same notification may be reprocessed and
/// stored again on recovery.
/// A live SignalR send runs only after that commit and never causes another write or another read.
/// </summary>
public sealed class NotificationConsumer : BackgroundService
{
    private const int MaxPollIntervalMs = 300_000;
    private static readonly TimeSpan PollTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan RecoverableErrorDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private readonly NotificationOptions _options;
    private readonly INotificationStore _store;
    private readonly ILiveNotificationPublisher _live;
    private readonly ILogger<NotificationConsumer> _logger;

    public NotificationConsumer(
        IOptions<NotificationOptions> options,
        INotificationStore store,
        ILiveNotificationPublisher live,
        ILogger<NotificationConsumer> logger)
    {
        _options = options.Value;
        _store = store;
        _live = live;
        _logger = logger;
    }

    /// <summary>Tests shorten the Redis retry so a failed store returns without waiting.</summary>
    internal TimeSpan RedisRetryBudget { get; set; } = TimeSpan.FromSeconds(30);

    internal TimeSpan RedisRetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>A stuck SignalR send must not stall the Kafka poll loop.</summary>
    internal TimeSpan BroadcastTimeout { get; set; } = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled
            || string.IsNullOrWhiteSpace(_options.BootstrapServers)
            || string.IsNullOrWhiteSpace(_options.Topic))
        {
            _logger.LogInformation("NotificationConsumer is disabled.");
            return;
        }

        // Run the blocking Kafka poll loop off the startup path so Kestrel starts immediately.
        await Task.Run(() => RunOuterLoopAsync(stoppingToken), CancellationToken.None);
    }

    private async Task RunOuterLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunConsumerSessionAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "NotificationConsumer session ended unexpectedly. Reconnecting in {DelaySeconds}s.", ReconnectDelay.TotalSeconds);
            }

            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            await DelaySafeAsync(ReconnectDelay, stoppingToken);
        }

        _logger.LogInformation("NotificationConsumer stopped.");
    }

    private async Task RunConsumerSessionAsync(CancellationToken stoppingToken)
    {
        var rebalance = new RebalanceGate();

        var config = new ConsumerConfig
        {
            BootstrapServers = _options.BootstrapServers,
            GroupId = string.IsNullOrWhiteSpace(_options.ConsumerGroupId) ? "dashop-api" : _options.ConsumerGroupId,
            ClientId = $"dashop-api-consumer-{Environment.MachineName}",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false,
            MaxPollIntervalMs = MaxPollIntervalMs,
            SessionTimeoutMs = 10_000,
            ReconnectBackoffMaxMs = 2000,
            BrokerAddressFamily = BrokerAddressFamily.V4,
            // Left on so a metadata refresh can see a topic the broker creates.
            // Subscribe itself does not create a topic (librdkafka since 1.6). Compose creates it.
            AllowAutoCreateTopics = true
        };

        using var consumer = new ConsumerBuilder<string, string>(config)
            .SetErrorHandler((_, error) =>
            {
                if (error.IsFatal)
                {
                    _logger.LogError("Kafka consumer fatal error ({Code}): {Reason}", error.Code, error.Reason);
                }
                else
                {
                    _logger.LogWarning("Kafka consumer error ({Code}): {Reason}", error.Code, error.Reason);
                }
            })
            .SetPartitionsAssignedHandler((_, partitions) =>
            {
                _logger.LogInformation(
                    "Kafka consumer {ClientId} assigned partitions: {Partitions}",
                    config.ClientId,
                    partitions.Count == 0
                        ? "(none)"
                        : string.Join(", ", partitions.Select(p => $"{p.Topic}[{p.Partition.Value}]")));
            })
            .SetPartitionsRevokedHandler((_, partitions) =>
            {
                rebalance.Bump();
                _logger.LogInformation(
                    "Kafka consumer partitions revoked: {Partitions}",
                    string.Join(", ", partitions.Select(p => $"{p.Topic}[{p.Partition.Value}]@{p.Offset.Value}")));
            })
            .SetPartitionsLostHandler((_, partitions) =>
            {
                rebalance.Bump();
                _logger.LogWarning(
                    "Kafka consumer partitions lost: {Partitions}",
                    string.Join(", ", partitions.Select(p => $"{p.Topic}[{p.Partition.Value}]@{p.Offset.Value}")));
            })
            .Build();

        consumer.Subscribe(_options.Topic);
        _logger.LogInformation(
            "NotificationConsumer {ClientId} subscribed to topic {Topic} in group {GroupId}",
            config.ClientId,
            _options.Topic,
            config.GroupId);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                ConsumeResult<string, string>? result;
                try
                {
                    result = consumer.Consume(PollTimeout);
                }
                catch (ConsumeException ex)
                {
                    if (ex.Error.IsFatal)
                    {
                        _logger.LogError(
                            ex,
                            "Fatal Kafka consume error ({Code}). Reconnecting consumer.",
                            ex.Error.Code);
                        return;
                    }

                    _logger.LogWarning(
                        "Recoverable Kafka consume error ({Code}): {Reason}",
                        ex.Error.Code,
                        ex.Error.Reason);
                    await DelaySafeAsync(RecoverableErrorDelay, stoppingToken);
                    continue;
                }
                catch (KafkaException ex)
                {
                    if (ex.Error.IsFatal)
                    {
                        _logger.LogError(ex, "Fatal Kafka error ({Code}). Reconnecting consumer.", ex.Error.Code);
                        return;
                    }

                    _logger.LogWarning(ex, "Recoverable Kafka error ({Code}): {Reason}", ex.Error.Code, ex.Error.Reason);
                    await DelaySafeAsync(RecoverableErrorDelay, stoppingToken);
                    continue;
                }

                if (result == null || result.IsPartitionEOF)
                {
                    continue;
                }

                var generationBeforeProcess = rebalance.Value;
                var rawValue = result.Message?.Value;

                if (!NotificationMessage.TryParseKafkaJson(rawValue, out var notification) || notification == null)
                {
                    _logger.LogWarning(
                        "Skipping malformed notification at {Topic}[{Partition}]@{Offset}. Preview: {Preview}",
                        result.Topic,
                        result.Partition.Value,
                        result.Offset.Value,
                        Truncate(rawValue));

                    if (!TryCommitOffset(consumer, result, generationBeforeProcess, rebalance))
                    {
                        return;
                    }

                    continue;
                }

                var completed = await TryCompleteAsync(
                    notification,
                    result.Topic,
                    result.Partition.Value,
                    result.Offset.Value,
                    () => TryCommitOffset(consumer, result, generationBeforeProcess, rebalance),
                    stoppingToken);
                if (!completed)
                {
                    return;
                }
            }
        }
        finally
        {
            try
            {
                consumer.Close();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Kafka consumer close failed during shutdown or reconnect.");
            }
        }
    }

    /// <summary>
    /// Stores, then commits, then tries a live send. Returns false when the session should
    /// reconnect without moving past this message. A failed live send still returns true.
    /// </summary>
    internal async Task<bool> TryCompleteAsync(
        NotificationMessage notification,
        string topic,
        int partition,
        long offset,
        Func<bool> commit,
        CancellationToken stoppingToken)
    {
        var stored = await StoreWithBoundedRetryAsync(notification, topic, partition, offset, stoppingToken);
        if (!stored)
        {
            return false;
        }

        if (!commit())
        {
            return false;
        }

        await BroadcastBestEffortAsync(notification, stoppingToken);
        return true;
    }

    private async Task<bool> StoreWithBoundedRetryAsync(
        NotificationMessage notification,
        string topic,
        int partition,
        long offset,
        CancellationToken stoppingToken)
    {
        var deadline = DateTime.UtcNow + RedisRetryBudget;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _store.SaveAsync(notification, stoppingToken);
                _logger.LogInformation(
                    "Stored notification {NotificationId} from {Topic}[{Partition}]@{Offset} in Redis.",
                    notification.Id,
                    topic,
                    partition,
                    offset);
                return true;
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException && stoppingToken.IsCancellationRequested)
                {
                    throw;
                }

                _logger.LogWarning(
                    ex,
                    "Failed to store notification {NotificationId} ({Topic}[{Partition}]@{Offset}) in Redis. Offset not committed.",
                    notification.Id,
                    topic,
                    partition,
                    offset);

                if (DateTime.UtcNow >= deadline)
                {
                    _logger.LogWarning(
                        "Redis unavailable for {BudgetSeconds}s while processing {Topic}[{Partition}]@{Offset}. " +
                        "Reconnecting consumer without committing offset so message is not lost.",
                        RedisRetryBudget.TotalSeconds,
                        topic,
                        partition,
                        offset);
                    return false;
                }

                await DelaySafeAsync(RedisRetryDelay, stoppingToken);
            }
        }

        return false;
    }

    private async Task BroadcastBestEffortAsync(NotificationMessage notification, CancellationToken stoppingToken)
    {
        if (stoppingToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(stoppingToken);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeoutCts.CancelAfter(BroadcastTimeout);
        try
        {
            await _live.PublishAsync(notification, timeoutCts.Token)
                .WaitAsync(BroadcastTimeout, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Live delivery failed for notification {NotificationId}. Redis already has it and the offset stays committed.",
                notification.Id);
        }
    }

    private bool TryCommitOffset(
        IConsumer<string, string> consumer,
        ConsumeResult<string, string> result,
        int generationBeforeProcess,
        RebalanceGate rebalance)
    {
        if (rebalance.Value != generationBeforeProcess)
        {
            _logger.LogWarning(
                "Partition rebalance occurred while processing {Topic}[{Partition}]@{Offset}. Skipping offset commit and reconnecting.",
                result.Topic,
                result.Partition.Value,
                result.Offset.Value);
            return false;
        }

        try
        {
            consumer.Commit(result);
            return true;
        }
        catch (KafkaException ex)
        {
            _logger.LogError(
                ex,
                "Failed to commit offset for {Topic}[{Partition}]@{Offset} ({Code}). Reconnecting consumer.",
                result.Topic,
                result.Partition.Value,
                result.Offset.Value,
                ex.Error.Code);
            return false;
        }
    }

    private static async Task DelaySafeAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(delay, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown
        }
    }

    private static string Truncate(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "<empty>";
        }

        return value.Length <= 120 ? value : value[..120] + "...";
    }

    private sealed class RebalanceGate
    {
        private int _value;

        public int Value => Volatile.Read(ref _value);

        public void Bump() => Interlocked.Increment(ref _value);
    }
}
