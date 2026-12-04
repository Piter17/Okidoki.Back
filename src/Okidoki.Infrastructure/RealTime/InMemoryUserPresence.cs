using Okidoki.App.Interfaces.Services.RealTime;

namespace Okidoki.Infrastructure.RealTime;

public class InMemoryUserPresence : IUserPresence
{
    private readonly Dictionary<long, HashSet<string>> connections = [];
    private readonly object sync = new();

    public Task<bool> AddConnectionAsync(
        long userId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        lock (sync)
        {
            if (!connections.TryGetValue(userId, out var userConnections))
            {
                userConnections = [];
                connections[userId] = userConnections;
            }

            var becameOnline = userConnections.Count == 0;
            if (userConnections.Add(connectionId))
                return Task.FromResult(becameOnline);
        }

        return Task.FromResult(false);
    }

    public Task<bool> RemoveConnectionAsync(
        long userId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        lock (sync)
        {
            if (!connections.TryGetValue(userId, out var userConnections)
                || !userConnections.Remove(connectionId))
            {
                return Task.FromResult(false);
            }

            var becameOffline = userConnections.Count == 0;
            if (becameOffline)
                connections.Remove(userId);
            return Task.FromResult(becameOffline);
        }
    }

    public Task<bool> IsOnlineAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (sync)
            return Task.FromResult(connections.TryGetValue(userId, out var userConnections)
                && userConnections.Count > 0);
    }

    public Task<IReadOnlyDictionary<long, bool>> GetOnlineStatesAsync(
        IEnumerable<long> userIds,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(userIds);

        lock (sync)
        {
            IReadOnlyDictionary<long, bool> states = userIds.Distinct().ToDictionary(
                userId => userId,
                userId => connections.TryGetValue(userId, out var userConnections)
                    && userConnections.Count > 0);
            return Task.FromResult(states);
        }
    }

    public IReadOnlySet<string> GetLocalConnectionIds(long userId)
    {
        lock (sync)
            return connections.TryGetValue(userId, out var userConnections)
                ? userConnections.ToHashSet()
                : [];
    }
}
