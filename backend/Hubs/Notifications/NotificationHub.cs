using Dashop.Api.Middleware;
using Dashop.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Dashop.Api.Hubs.Notifications;

/// <summary>
/// Receives live notifications. Clients listen; they cannot publish.
/// The path stays under /api so the HttpOnly auth cookie is sent.
/// </summary>
[Authorize(Roles = "Admin,Operator,Viewer")]
public sealed class NotificationHub(
    ILogger<NotificationHub> logger,
    NotificationConnectionRegistry registry,
    NotificationAccess access) : Hub
{
    public const string Path = "/api/hubs/notifications";
    public const string ClientMethod = "notification";

    public override async Task OnConnectedAsync()
    {
        var userId = Context.User is null ? null : AuthService.UserId(Context.User);
        if (string.IsNullOrEmpty(userId))
        {
            Context.Abort();
            return;
        }

        // Register before the database check so a delete that commits during
        // this handshake still finds the socket, or the check below rejects it.
        registry.Add(userId, Context);
        var allowed = true;
        try
        {
            allowed = await access.AllowsAsync(userId, Context.ConnectionAborted);
        }
        catch (Exception ex) when (DatabaseAvailability.IsUnavailable(ex))
        {
            logger.LogWarning(
                ex,
                "Kept notification connection {ConnectionId} because MySQL is unavailable.",
                Context.ConnectionId);
        }

        if (!allowed || !registry.Contains(userId, Context.ConnectionId))
        {
            registry.Remove(userId, Context.ConnectionId);
            Context.Abort();
            return;
        }

        logger.LogInformation(
            "Notification hub connected. Replica {Replica} Connection {ConnectionId}",
            Environment.MachineName,
            Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = Context.User is null ? null : AuthService.UserId(Context.User);
        if (!string.IsNullOrEmpty(userId))
        {
            registry.Remove(userId, Context.ConnectionId);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
