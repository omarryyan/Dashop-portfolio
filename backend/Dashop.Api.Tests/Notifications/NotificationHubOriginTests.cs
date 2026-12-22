using Dashop.Api.Hubs.Notifications;
using Microsoft.AspNetCore.Http;

namespace Dashop.Api.Tests.Notifications;

public sealed class NotificationHubOriginTests
{
    private static readonly string[] Trusted = ["http://localhost:4200", "http://127.0.0.1:4200"];

    [Theory]
    [InlineData("http://localhost:4200", true)]
    [InlineData("http://127.0.0.1:4200", true)]
    [InlineData("HTTP://LOCALHOST:4200", true)]
    [InlineData("https://evil.example", false)]
    [InlineData("", false)]
    public void HubWebSocket_AllowsOnlyTrustedOrigins(string origin, bool allowed)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = NotificationHub.Path;
        context.Request.Headers.Upgrade = "websocket";
        context.Request.Headers.Connection = "Upgrade";
        if (origin.Length > 0)
        {
            context.Request.Headers.Origin = origin;
        }

        Assert.Equal(allowed, NotificationHubOrigin.IsAllowed(context.Request, Trusted));
    }

    [Fact]
    public void OrdinaryApiRequest_IsNotSubjectToTheWebSocketOriginRule()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/stations";
        context.Request.Method = HttpMethods.Get;
        context.Request.Headers.Origin = "https://evil.example";

        Assert.True(NotificationHubOrigin.IsAllowed(context.Request, Trusted));
        Assert.False(NotificationHubOrigin.IsHubWebSocket(context.Request));
    }
}
