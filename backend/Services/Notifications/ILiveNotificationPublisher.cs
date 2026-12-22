using Dashop.Api.Dtos.Notifications;

namespace Dashop.Api.Services.Notifications;

public interface ILiveNotificationPublisher
{
    Task PublishAsync(NotificationMessage message, CancellationToken cancellationToken);
}
