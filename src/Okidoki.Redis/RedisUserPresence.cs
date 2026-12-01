using System.Collections.Concurrent;
using System.Globalization;
using Okidoki.App.Interfaces.Services.RealTime;
using StackExchange.Redis;

namespace Okidoki.Redis;

public sealed class RedisUserPresence : IUserPresence
{
    private const string AddConnectionScript = """
        local now = tonumber(ARGV[1])
        redis.call('ZREMRANGEBYSCORE', KEYS[2], '-inf', now)
        local was_online = redis.call('ZCARD', KEYS[2]) > 0
        redis.call('SET', KEYS[1], ARGV[4], 'PX', ARGV[3])
        redis.call('ZADD', KEYS[2], ARGV[2], ARGV[5])
        local latest = redis.call('ZREVRANGE', KEYS[2], 0, 0, 'WITHSCORES')
        if latest[2] then
            redis.call('ZADD', KEYS[3], latest[2], ARGV[4])
        else
            redis.call('ZREM', KEYS[3], ARGV[4])
        end
        if was_online then
            return 0
        end
        return 1
        """;

    private const string RemoveConnectionScript = """
        local now = tonumber(ARGV[1])
        local count_before = redis.call('ZCARD', KEYS[2])
        local active_before = redis.call('ZCOUNT', KEYS[2], '(' .. ARGV[1], '+inf')
        redis.call('ZREMRANGEBYSCORE', KEYS[2], '-inf', now)
        redis.call('ZREM', KEYS[2], ARGV[3])
        redis.call('DEL', KEYS[1])
        local active_after = redis.call('ZCOUNT', KEYS[2], '(' .. ARGV[1], '+inf')
        local latest = redis.call('ZREVRANGE', KEYS[2], 0, 0, 'WITHSCORES')
        if latest[2] then
            redis.call('ZADD', KEYS[3], latest[2], ARGV[2])
        else
            redis.call('ZREM', KEYS[3], ARGV[2])
        end
        if active_after > 0 then
            return 0
        end
        if active_before > 0 or count_before > 0 then
            return 1
        end
        return 0
        """;

    private const string OnlineStatesScript = """
        local now = ARGV[1]
        local states = {}
        for index, key in ipairs(KEYS) do
            states[index] = redis.call('ZCOUNT', key, '(' .. now, '+inf') > 0 and 1 or 0
        end
        return states
        """;

    private const string HeartbeatScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[3] then
            return 0
        end
        redis.call('PEXPIRE', KEYS[1], ARGV[2])
        redis.call('ZADD', KEYS[2], ARGV[1], ARGV[4])
        local latest = redis.call('ZREVRANGE', KEYS[2], 0, 0, 'WITHSCORES')
        if latest[2] then
            redis.call('ZADD', KEYS[3], latest[2], ARGV[3])
        end
        return 1
        """;

    private const string SweepScript = """
        local now = tonumber(ARGV[1])
        local count_before = redis.call('ZCARD', KEYS[1])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', now)
        local active_after = redis.call('ZCOUNT', KEYS[1], '(' .. ARGV[1], '+inf')
        local latest = redis.call('ZREVRANGE', KEYS[1], 0, 0, 'WITHSCORES')
        if latest[2] then
            redis.call('ZADD', KEYS[2], latest[2], ARGV[2])
        else
            redis.call('ZREM', KEYS[2], ARGV[2])
        end
        if count_before > 0 and active_after == 0 then
            return 1
        end
        return 0
        """;

    private readonly IDatabase database;
    private readonly string keyPrefix;
    private readonly string instanceId;
    private readonly RedisUserPresenceOptions options;
    private readonly TimeProvider timeProvider;
    private readonly ConcurrentDictionary<string, long> localConnections = new();
    private readonly long leaseMilliseconds;

    public RedisUserPresence(
        IConnectionMultiplexer connection,
        string keyPrefix,
        string instanceId,
        RedisUserPresenceOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPrefix);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        options ??= new RedisUserPresenceOptions();
        options.Validate();

        database = connection.GetDatabase();
        this.keyPrefix = keyPrefix.TrimEnd(':');
        this.instanceId = instanceId;
        this.options = options;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        leaseMilliseconds = checked((long)this.options.LeaseDuration.TotalMilliseconds);
        if (leaseMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(options.LeaseDuration),
                "The lease duration must be at least one millisecond.");
    }

    public RedisUserPresence(
        IConnectionMultiplexer connection,
        string keyPrefix,
        long instanceId,
        RedisUserPresenceOptions? options = null,
        TimeProvider? timeProvider = null)
        : this(
            connection,
            keyPrefix,
            instanceId.ToString(CultureInfo.InvariantCulture),
            options,
            timeProvider)
    {
    }

    public TimeSpan HeartbeatInterval => options.HeartbeatInterval;
    public TimeSpan SweepInterval => options.SweepInterval;

    public async Task<bool> AddConnectionAsync(
        long userId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ValidateLocalConnection(userId, connectionId);

        var now = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var expiresAt = now + leaseMilliseconds;
        var member = GetMember(connectionId);
        var result = await database.ScriptEvaluateAsync(
            AddConnectionScript,
            [GetLeaseKey(connectionId), GetUserConnectionsKey(userId), UsersKey],
            [
                now,
                expiresAt,
                leaseMilliseconds,
                userId.ToString(CultureInfo.InvariantCulture),
                member,
            ]);
        localConnections[connectionId] = userId;
        return (long)result == 1;
    }

    public async Task<bool> RemoveConnectionAsync(
        long userId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        RemoveLocalConnection(userId, connectionId);

        var now = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var result = await database.ScriptEvaluateAsync(
            RemoveConnectionScript,
            [GetLeaseKey(connectionId), GetUserConnectionsKey(userId), UsersKey],
            [
                now,
                userId.ToString(CultureInfo.InvariantCulture),
                GetMember(connectionId),
            ]);
        return (long)result == 1;
    }

    public async Task<bool> IsOnlineAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        var states = await GetOnlineStatesAsync([userId], cancellationToken);
        return states[userId];
    }

    public async Task<IReadOnlyDictionary<long, bool>> GetOnlineStatesAsync(
        IEnumerable<long> userIds,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(userIds);
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<long, bool>();

        var now = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var evaluated = await database.ScriptEvaluateAsync(
            OnlineStatesScript,
            ids.Select(GetUserConnectionsKey).ToArray(),
            [now]);
        cancellationToken.ThrowIfCancellationRequested();
        var result = (RedisResult[]?)evaluated
            ?? throw new InvalidOperationException("Redis returned an invalid online-state response.");

        return ids.Select((userId, index) => (userId, isOnline: (long)result[index] == 1))
            .ToDictionary(item => item.userId, item => item.isOnline);
    }

    public async Task<int> HeartbeatAsync(CancellationToken cancellationToken = default)
    {
        var connections = localConnections.ToArray();
        if (connections.Length == 0)
            return 0;

        var now = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var expiresAt = now + leaseMilliseconds;
        var renewed = 0;

        foreach (var connection in connections)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var userId = connection.Value;
            var result = await database.ScriptEvaluateAsync(
                HeartbeatScript,
                [GetLeaseKey(connection.Key), GetUserConnectionsKey(userId), UsersKey],
                [
                    expiresAt,
                    leaseMilliseconds,
                    userId.ToString(CultureInfo.InvariantCulture),
                    GetMember(connection.Key),
                ]);

            if ((long)result == 1)
            {
                renewed++;
            }
            else
            {
                RemoveLocalConnection(userId, connection.Key);
            }
        }

        return renewed;
    }

    public Task<int> RefreshLeasesAsync(CancellationToken cancellationToken = default)
        => HeartbeatAsync(cancellationToken);

    public async Task<IReadOnlyList<long>> SweepExpiredAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var userIds = await database.SortedSetRangeByScoreAsync(
            UsersKey,
            stop: now,
            take: options.SweepBatchSize);
        var transitionedOffline = new List<long>(userIds.Length);

        foreach (var value in userIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var userId = long.Parse(value.ToString(), CultureInfo.InvariantCulture);
            var result = await database.ScriptEvaluateAsync(
                SweepScript,
                [GetUserConnectionsKey(userId), UsersKey],
                [now, userId.ToString(CultureInfo.InvariantCulture)]);
            if ((long)result == 1)
                transitionedOffline.Add(userId);
        }

        return transitionedOffline;
    }

    public Task<IReadOnlyList<long>> SweepAsync(
        CancellationToken cancellationToken = default)
        => SweepExpiredAsync(cancellationToken);

    public IReadOnlySet<string> GetLocalConnectionIds(long userId)
        => localConnections
            .Where(connection => connection.Value == userId)
            .Select(connection => connection.Key)
            .ToHashSet();

    private RedisKey UsersKey => $"{keyPrefix}:presence:users";

    private RedisKey GetUserConnectionsKey(long userId)
        => $"{keyPrefix}:presence:user:{userId.ToString(CultureInfo.InvariantCulture)}:connections";

    private RedisKey GetLeaseKey(string connectionId)
        => $"{keyPrefix}:presence:lease:{GetMember(connectionId)}";

    private string GetMember(string connectionId) => $"{instanceId}:{connectionId}";

    private void ValidateLocalConnection(long userId, string connectionId)
    {
        if (localConnections.TryGetValue(connectionId, out var existingUserId)
            && existingUserId != userId)
        {
            throw new InvalidOperationException(
                $"Connection '{connectionId}' is already associated with user {existingUserId}.");
        }
    }

    private void RemoveLocalConnection(long userId, string connectionId)
    {
        if (localConnections.TryGetValue(connectionId, out var localUserId)
            && localUserId == userId)
        {
            ((ICollection<KeyValuePair<string, long>>)localConnections)
                .Remove(new KeyValuePair<string, long>(connectionId, userId));
        }
    }

}
