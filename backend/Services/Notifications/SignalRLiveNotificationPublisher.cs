using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Hubs.Notifications;
using Microsoft.AspNetCore.SignalR;

namespace Dashop.Api.Services.Notifications;

public sealed class SignalRLiveNotificationPublisher(IHubContext<NotificationHub> hub) : ILiveNotificationPublisher
{
    public Task PublishAsync(NotificationMessage message, CancellationToken cancellationToken) =>
        hub.Clients.All.SendAsync(NotificationHub.ClientMethod, message, cancellationToken);
}
