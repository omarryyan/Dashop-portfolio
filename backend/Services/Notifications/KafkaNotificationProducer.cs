using Confluent.Kafka;
using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Exceptions;
using Dashop.Api.Options.Notifications;
using Microsoft.Extensions.Options;

namespace Dashop.Api.Services.Notifications;

/// <summary>
/// One shared producer for the process. It is created on the first publish and
/// disposed when the application stops. A failed publish keeps the same client
/// so the next request can reconnect after Kafka returns.
/// </summary>
public sealed class KafkaNotificationProducer : INotificationProducer, IDisposable
{
    private readonly NotificationOptions _options;
    private readonly ILogger<KafkaNotificationProducer> _logger;
    private readonly object _gate = new();
    private IProducer<string, string>? _producer;

    public KafkaNotificationProducer(IOptions<NotificationOptions> options, ILogger<KafkaNotificationProducer> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task ProduceAsync(NotificationMessage notification, CancellationToken cancellationToken)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(_options.BootstrapServers) || string.IsNullOrWhiteSpace(_options.Topic))
        {
            throw new ApiException(StatusCodes.Status503ServiceUnavailable, "Notifications are unavailable.");
        }

        var producer = GetOrCreate();
        var message = new Message<string, string>
        {
            Key = notification.Id,
            Value = notification.ToKafkaJson()
        };

        try
        {
            var result = await producer.ProduceAsync(_options.Topic, message, cancellationToken);
            if (result.Status != PersistenceStatus.Persisted)
            {
                _logger.LogError(
                    "Kafka did not persist notification {NotificationId}. Status {Status}",
                    notification.Id,
                    result.Status);
                throw new ApiException(StatusCodes.Status503ServiceUnavailable, "Notifications are unavailable.");
            }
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
            _logger.LogError(ex, "Failed to publish notification {NotificationId} to Kafka", notification.Id);
            throw new ApiException(StatusCodes.Status503ServiceUnavailable, "Notifications are unavailable.");
        }
    }

    public void Dispose()
    {
        var producer = _producer;
        if (producer == null)
        {
            return;
        }

        try
        {
            producer.Flush(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Kafka producer flush failed during shutdown");
        }

        producer.Dispose();
        _producer = null;
    }

    private IProducer<string, string> GetOrCreate()
    {
        if (_producer != null)
        {
            return _producer;
        }

        lock (_gate)
        {
            if (_producer != null)
            {
                return _producer;
            }

            var config = new ProducerConfig
            {
                BootstrapServers = _options.BootstrapServers,
                Acks = Acks.All,
                MessageTimeoutMs = 5000,
                ClientId = "dashop-api",
                BrokerAddressFamily = BrokerAddressFamily.V4,
                // Same client default as the consumer: the first publish can create the topic.
                AllowAutoCreateTopics = true
            };
            _producer = new ProducerBuilder<string, string>(config).Build();
            return _producer;
        }
    }
}
