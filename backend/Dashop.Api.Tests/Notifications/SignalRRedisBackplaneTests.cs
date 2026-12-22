using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Dashop.Api.Tests.Notifications;

public sealed class SignalRRedisBackplaneTests
{
    private const string RedisConnectionString = "127.0.0.1:6379";
    private const string ChannelPrefix = "DashopSignalRTest";
    private const string ListKey = "admin-notifications";

    [Fact]
    public async Task OneSend_ReachesTheOtherHostOnce_AndDoesNotWriteTheNotificationList()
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

        var id = Guid.NewGuid().ToString("N");
        await using var redis = await ConnectionMultiplexer.ConnectAsync(RedisConnectionString);
        var listLengthBefore = await redis.GetDatabase().ListLengthAsync(ListKey);

        await using var hostA = await StartHostAsync();
        await using var hostB = await StartHostAsync();
        await using var clientA = CreateClient(hostA);
        await using var clientB = CreateClient(hostB);

        var countA = 0;
        var countB = 0;
        var firstA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        clientA.On<string>("notification", value =>
        {
            if (value != id)
            {
                return;
            }

            if (Interlocked.Increment(ref countA) == 1)
            {
                firstA.TrySetResult();
            }
        });
        clientB.On<string>("notification", value =>
        {
            if (value != id)
            {
                return;
            }

            if (Interlocked.Increment(ref countB) == 1)
            {
                firstB.TrySetResult();
            }
        });

        await clientA.StartAsync();
        await clientB.StartAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(250));

        var hub = hostA.Services.GetRequiredService<IHubContext<BackplaneProbeHub>>();
        await hub.Clients.All.SendAsync("notification", id);

        var both = Task.WhenAll(firstA.Task, firstB.Task);
        var completed = await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(both, completed);

        await Task.Delay(TimeSpan.FromMilliseconds(400));
        Assert.Equal(1, Volatile.Read(ref countA));
        Assert.Equal(1, Volatile.Read(ref countB));
        Assert.Equal(listLengthBefore, await redis.GetDatabase().ListLengthAsync(ListKey));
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
        builder.Services.AddSignalR().AddStackExchangeRedis(RedisConnectionString, options =>
        {
            options.Configuration.ChannelPrefix = RedisChannel.Literal(ChannelPrefix);
            options.Configuration.AbortOnConnectFail = false;
            options.Configuration.ConnectTimeout = 5000;
        });

        var app = builder.Build();
        app.MapHub<BackplaneProbeHub>("/probe");
        await app.StartAsync();
        return app;
    }

    private static HubConnection CreateClient(WebApplication host)
    {
        var address = host.Urls.Single(url => url.StartsWith("http://", StringComparison.Ordinal));
        return new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(address), "probe"))
            .Build();
    }

    private sealed class BackplaneProbeHub : Hub;
}
