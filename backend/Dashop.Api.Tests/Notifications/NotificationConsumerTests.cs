using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Options.Notifications;
using Dashop.Api.Services.Notifications;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dashop.Api.Tests.Notifications;

public sealed class NotificationConsumerTests
{
    [Fact]
    public async Task TryCompleteAsync_RedisFailure_DoesNotCommitOrBroadcast()
    {
        var store = new InMemoryNotificationStore { Failure = new InvalidOperationException("redis down") };
        var publisher = new RecordingPublisher();
        var consumer = CreateConsumer(store, publisher);
        consumer.RedisRetryBudget = TimeSpan.FromMilliseconds(-1);
        var commits = 0;

        var completed = await consumer.TryCompleteAsync(
            Sample(),
            "admin-notifications",
            0,
            4,
            () =>
            {
                commits++;
                return true;
            },
            CancellationToken.None);

        Assert.False(completed);
        Assert.Equal(0, commits);
        Assert.Equal(0, publisher.Calls);
        store.Failure = null;
        Assert.Empty(await store.GetLatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TryCompleteAsync_CommitFailure_DoesNotBroadcastOrWriteAgain()
    {
        var store = new InMemoryNotificationStore();
        var publisher = new RecordingPublisher();
        var consumer = CreateConsumer(store, publisher);

        var completed = await consumer.TryCompleteAsync(
            Sample(),
            "admin-notifications",
            0,
            5,
            () => false,
            CancellationToken.None);

        Assert.False(completed);
        Assert.Equal(0, publisher.Calls);
        Assert.Single(await store.GetLatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TryCompleteAsync_BroadcastFailure_KeepsTheStoredItemAndDoesNotWriteAgain()
    {
        var store = new InMemoryNotificationStore();
        var publisher = new RecordingPublisher { Error = new InvalidOperationException("socket stalled") };
        var consumer = CreateConsumer(store, publisher);
        var commits = 0;

        var completed = await consumer.TryCompleteAsync(
            Sample(),
            "admin-notifications",
            0,
            6,
            () =>
            {
                commits++;
                return true;
            },
            CancellationToken.None);

        Assert.True(completed);
        Assert.Equal(1, commits);
        Assert.Equal(1, publisher.Calls);
        Assert.Single(await store.GetLatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TryCompleteAsync_HungBroadcast_ReturnsWithoutBlockingTheConsumer()
    {
        var store = new InMemoryNotificationStore();
        var publisher = new HungPublisher();
        var consumer = CreateConsumer(store, publisher);
        consumer.BroadcastTimeout = TimeSpan.FromMilliseconds(150);
        var commits = 0;

        var completed = await consumer.TryCompleteAsync(
            Sample(),
            "admin-notifications",
            0,
            7,
            () =>
            {
                commits++;
                return true;
            },
            CancellationToken.None);

        Assert.True(completed);
        Assert.Equal(1, commits);
        Assert.Single(await store.GetLatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TryCompleteAsync_ShutdownDuringBroadcast_CancelsAndDoesNotWriteAgain()
    {
        var store = new InMemoryNotificationStore();
        var publisher = new BlockingPublisher();
        var consumer = CreateConsumer(store, publisher);
        consumer.BroadcastTimeout = TimeSpan.FromSeconds(5);
        using var stopping = new CancellationTokenSource();
        var commits = 0;

        var completing = consumer.TryCompleteAsync(
            Sample(),
            "admin-notifications",
            0,
            8,
            () =>
            {
                commits++;
                return true;
            },
            stopping.Token);

        await publisher.Started.WaitAsync(TimeSpan.FromSeconds(2));
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => completing);
        Assert.Equal(1, commits);
        Assert.Single(await store.GetLatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TryCompleteAsync_AfterStoreAndCommit_BroadcastsTheSameNotification()
    {
        var store = new InMemoryNotificationStore();
        var publisher = new RecordingPublisher();
        var consumer = CreateConsumer(store, publisher);
        var message = Sample();

        var completed = await consumer.TryCompleteAsync(
            message,
            "admin-notifications",
            0,
            9,
            () => true,
            CancellationToken.None);

        Assert.True(completed);
        Assert.Same(message, publisher.Last);
    }

    private static NotificationConsumer CreateConsumer(InMemoryNotificationStore store, ILiveNotificationPublisher publisher)
    {
        return new NotificationConsumer(
            Microsoft.Extensions.Options.Options.Create(new NotificationOptions { Enabled = false }),
            store,
            publisher,
            NullLogger<NotificationConsumer>.Instance);
    }

    private static NotificationMessage Sample() => new()
    {
        Id = "11111111-1111-1111-1111-111111111111",
        Title = "Disk almost full",
        Body = "Check the log disk.",
        Severity = "Warning",
        CreatedAt = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc),
        SentBy = "admin"
    };

    private sealed class RecordingPublisher : ILiveNotificationPublisher
    {
        public int Calls { get; private set; }
        public NotificationMessage? Last { get; private set; }
        public Exception? Error { get; set; }

        public Task PublishAsync(NotificationMessage message, CancellationToken cancellationToken)
        {
            Calls++;
            Last = message;
            if (Error != null)
            {
                return Task.FromException(Error);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class HungPublisher : ILiveNotificationPublisher
    {
        public Task PublishAsync(NotificationMessage message, CancellationToken cancellationToken) =>
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously).Task;
    }

    private sealed class BlockingPublisher : ILiveNotificationPublisher
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public async Task PublishAsync(NotificationMessage message, CancellationToken cancellationToken)
        {
            _started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }
}
