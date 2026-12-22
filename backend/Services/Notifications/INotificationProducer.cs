using Dashop.Api.Dtos.Notifications;

namespace Dashop.Api.Services.Notifications;

public interface INotificationProducer
{
    Task ProduceAsync(NotificationMessage notification, CancellationToken cancellationToken);
}
