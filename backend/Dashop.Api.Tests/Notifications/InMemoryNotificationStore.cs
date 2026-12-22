using Dashop.Api.Dtos.Notifications;
using Dashop.Api.Services.Notifications;

namespace Dashop.Api.Tests.Notifications;

public sealed class InMemoryNotificationStore : INotificationStore
{
    private readonly List<NotificationMessage> _items = [];

    public Exception? Failure { get; set; }

    public void SetItems(IEnumerable<NotificationMessage> items)
    {
        _items.Clear();
        _items.AddRange(items);
    }

    public void Clear() => _items.Clear();

    public Task SaveAsync(NotificationMessage notification, CancellationToken cancellationToken)
    {
        if (Failure != null)
        {
            return Task.FromException(Failure);
        }

        _items.Insert(0, notification);
        if (_items.Count > 20)
        {
            _items.RemoveRange(20, _items.Count - 20);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<NotificationMessage>> GetLatestAsync(CancellationToken cancellationToken)
    {
        if (Failure != null)
        {
            return Task.FromException<IReadOnlyList<NotificationMessage>>(Failure);
        }

        return Task.FromResult<IReadOnlyList<NotificationMessage>>(_items.ToList());
    }
}
