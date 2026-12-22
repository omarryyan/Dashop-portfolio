using Dashop.Api.Hubs.Notifications;
using Dashop.Api.Services.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Dashop.Api.Tests.Notifications;

public sealed class SessionRevocationRedisTests
{
    private const string RedisConnectionString = "127.0.0.1:6379";

    [Fact]
    public async Task Publish_AbortsOnlyThatUserOnTheOtherHost()
    {
        var required = string.Equals(
            Environment.GetEnvironmentVariable("DASHOP_REDIS_BACKPLANE_TEST"),
            "1",
            StringComparison.Ordinal);
        if (!await RedisAcceptsPingAsync())
        {
            if (required)
            {
                Assert.Fail($"DASHOP_REDIS_BACKPLANE_TEST=1 but Redis at {RedisConnectionString} did not answer PING.");
            }

            return;
        }

        var deletedId = "u-" + Guid.NewGuid().ToString("N");
        var keptId = "u-" + Guid.NewGuid().ToString("N");
        await using var hostA = await StartHostAsync();
        await using var hostB = await StartHostAsync();
        await using var deleted = CreateClient(hostB, deletedId);
        await using var kept = CreateClient(hostB, keptId);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        deleted.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };

        await deleted.StartAsync();
        await kept.StartAsync();
        await hostA.Services.GetRequiredService<SessionRevocationBus>().PublishAsync(deletedId);

        var finished = await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(closed.Task, finished);
        Assert.Equal(HubConnectionState.Disconnected, deleted.State);
        Assert.Equal(HubConnectionState.Connected, kept.State);
        await kept.StopAsync();
    }

    private static async Task<bool> RedisAcceptsPingAsync()
    {
        try
        {
            var config = ConfigurationOptions.Parse(RedisConnectionString);
            config.AbortOnConnectFail = true;
            config.ConnectTimeout = 1000;
            await using var connection = await ConnectionMultiplexer.ConnectAsync(config);
            await connection.GetDatabase().PingAsync();
            return connection.IsConnected;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async Task<WebApplication> StartHostAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Notifications:RedisConnectionString"] = RedisConnectionString
        });
        builder.Services.AddSingleton<NotificationConnectionRegistry>();
        builder.Services.AddSingleton<SessionRevocationBus>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SessionRevocationBus>());
        builder.Services.AddSignalR();

        var app = builder.Build();
        app.MapHub<RevocationProbeHub>("/probe");
        await app.StartAsync();
        return app;
    }

    private static HubConnection CreateClient(WebApplication host, string userId)
    {
        var address = host.Urls.Single(url => url.StartsWith("http://", StringComparison.Ordinal));
        return new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(address), "probe?userId=" + Uri.EscapeDataString(userId)))
            .Build();
    }

    private sealed class RevocationProbeHub(NotificationConnectionRegistry registry) : Hub
    {
        public override Task OnConnectedAsync()
        {
            var userId = Context.GetHttpContext()?.Request.Query["userId"].ToString();
            if (!string.IsNullOrWhiteSpace(userId))
            {
                registry.Add(userId, Context);
            }

            return base.OnConnectedAsync();
        }
    }
}
