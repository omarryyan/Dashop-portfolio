using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Services.Notifications;

namespace Dashop.Api.Tests.Notifications;

/// <summary>Stands in for Kafka. Tests never open a broker connection.</summary>
public sealed class RecordingNotificationProducer : INotificationProducer
{
    public NotificationMessage? Last { get; private set; }
    public Exception? Failure { get; set; }

    public Task ProduceAsync(NotificationMessage notification, CancellationToken cancellationToken)
    {
        if (Failure != null)
        {
            throw Failure;
        }

        Last = notification;
        return Task.CompletedTask;
    }
}
