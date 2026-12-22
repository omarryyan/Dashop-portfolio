using Microsoft.AspNetCore.Authentication;

namespace Dashop.Api.Hubs.Notifications;

/// <summary>
/// WebSocket handshakes are not covered by CORS. The hub allows only the configured frontend origins.
/// </summary>
public static class NotificationHubOrigin
{
    public static bool IsHubWebSocket(HttpRequest request) =>
        request.Path.StartsWithSegments(NotificationHub.Path) && IsWebSocketUpgrade(request);

    public static bool IsWebSocketUpgrade(HttpRequest request)
    {
        if (request.Headers.Upgrade.ToString().Contains("websocket", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return request.HttpContext.WebSockets.IsWebSocketRequest;
    }

    public static bool IsNegotiatePost(HttpRequest request) =>
        HttpMethods.IsPost(request.Method)
        && request.Path.StartsWithSegments($"{NotificationHub.Path}/negotiate");

    /// <summary>
    /// Non-WebSocket requests are ignored. A hub WebSocket is allowed only when its Origin is trusted.
    /// A missing Origin is rejected.
    /// </summary>
    public static bool IsAllowed(HttpRequest request, IEnumerable<string> trustedOrigins)
    {
        if (!IsHubWebSocket(request))
        {
            return true;
        }

        var origin = request.Headers.Origin.ToString().Trim();
        if (origin.Length == 0)
        {
            return false;
        }

        foreach (var trusted in trustedOrigins)
        {
            if (string.Equals(trusted.Trim(), origin, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// JWT clock skew still accepts a just-expired token on REST calls.
    /// The hub uses the ticket expiry instead, so a closed connection cannot reconnect during that window.
    /// </summary>
    public static bool AuthenticationExpired(HttpContext context)
    {
        var expires = context.Features.Get<IAuthenticateResultFeature>()
            ?.AuthenticateResult
            ?.Properties
            ?.ExpiresUtc;
        return expires.HasValue && expires.Value <= DateTimeOffset.UtcNow;
    }
}
