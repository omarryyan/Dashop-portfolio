using Dashop.Api.Dtos.Notifications;

namespace Dashop.Api.Services.Notifications;

public interface INotificationStore
{
    Task SaveAsync(NotificationMessage notification, CancellationToken cancellationToken);

    Task<IReadOnlyList<NotificationMessage>> GetLatestAsync(CancellationToken cancellationToken);
}
