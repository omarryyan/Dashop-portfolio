using Dashop.Api.Hubs.Notifications;

namespace Dashop.Api.Services.Auth;

public sealed class UserConnectionRevoker(
    NotificationConnectionRegistry registry,
    SessionRevocationBus bus) : IUserConnectionRevoker
{
    public async Task RevokeAsync(string userId, CancellationToken cancellationToken = default)
    {
        registry.Abort(userId);
        await bus.PublishAsync(userId, cancellationToken);
    }
}
