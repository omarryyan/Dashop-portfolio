using Microsoft.AspNetCore.SignalR;

namespace Dashop.Api.Hubs.Notifications;

/// <summary>
/// Sockets owned by this process. This is not a cache of who may sign in.
/// </summary>
public sealed class NotificationConnectionRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<string, HubCallerContext>> _byUser = new(StringComparer.Ordinal);

    public void Add(string userId, HubCallerContext context)
    {
        lock (_gate)
        {
            if (!_byUser.TryGetValue(userId, out var connections))
            {
                connections = new Dictionary<string, HubCallerContext>(StringComparer.Ordinal);
                _byUser[userId] = connections;
            }

            connections[context.ConnectionId] = context;
        }
    }

    public void Remove(string userId, string connectionId)
    {
        lock (_gate)
        {
            if (!_byUser.TryGetValue(userId, out var connections))
            {
                return;
            }

            connections.Remove(connectionId);
            if (connections.Count == 0)
            {
                _byUser.Remove(userId);
            }
        }
    }

    public bool Contains(string userId, string connectionId)
    {
        lock (_gate)
        {
            return _byUser.TryGetValue(userId, out var connections)
                && connections.ContainsKey(connectionId);
        }
    }

    public IReadOnlyList<string> UserIds()
    {
        lock (_gate)
        {
            return _byUser.Keys.ToArray();
        }
    }

    public void Abort(string userId)
    {
        List<HubCallerContext> contexts;
        lock (_gate)
        {
            if (!_byUser.Remove(userId, out var connections))
            {
                return;
            }

            contexts = connections.Values.ToList();
        }

        foreach (var context in contexts)
        {
            try
            {
                context.Abort();
            }
            catch (Exception)
            {
                // The socket is already gone.
            }
        }
    }
}
