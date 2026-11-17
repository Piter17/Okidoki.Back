using System.Globalization;
using System.Text.Json;
using StackExchange.Redis;

namespace Okidoki.Redis;

/// <summary>
/// Stores complete guild authorization snapshots with version-fenced writes.
/// It must not be used for authorization until synchronization and recovery are complete.
/// </summary>
public sealed class RedisGuildAuthorizationStore
{
    private const string UpdateScript = """
        local current = redis.call('HGET', KEYS[1], 'version')
        if not current or current < ARGV[1] then
            redis.call('HSET', KEYS[1], 'version', ARGV[1], 'payload', ARGV[2])
            return 1
        end
        return 0
        """;
    private readonly IDatabase database;
    private readonly string keyPrefix;

    public RedisGuildAuthorizationStore(IConnectionMultiplexer connection, string keyPrefix)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPrefix);
        database = connection.GetDatabase();
        this.keyPrefix = keyPrefix;
    }

    public async Task<GuildAuthorizationSnapshot?> GetAsync(long guildId)
    {
        var value = await database.HashGetAsync(GetKey(guildId), "payload");
        if (value.IsNull || value.ToString().Length == 0)
            return null;

        var snapshot = JsonSerializer.Deserialize<GuildAuthorizationSnapshot>(value.ToString())
            ?? throw new JsonException("The guild authorization snapshot is null.");
        Validate(snapshot);
        if (snapshot.GuildId != guildId)
            throw new JsonException("The guild authorization snapshot does not match its key.");

        return snapshot;
    }

    public async Task<bool> SetAsync(GuildAuthorizationSnapshot snapshot, long version)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Validate(snapshot);
        return await WriteAsync(snapshot.GuildId, version, JsonSerializer.Serialize(snapshot));
    }

    public Task<bool> DeleteAsync(long guildId, long version)
        => WriteAsync(guildId, version, "");

    private async Task<bool> WriteAsync(long guildId, long version, string payload)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        var result = await database.ScriptEvaluateAsync(
            UpdateScript,
            [GetKey(guildId)],
            [version.ToString("D19", CultureInfo.InvariantCulture), payload]);
        return (long)result == 1;
    }

    private RedisKey GetKey(long guildId)
        => $"{keyPrefix}:authorization:guild:v1:{guildId.ToString(CultureInfo.InvariantCulture)}";

    private static void Validate(GuildAuthorizationSnapshot snapshot)
    {
        if (snapshot.MemberIds is null || snapshot.Roles is null
            || snapshot.Roles.Any(role => role is null || role.MemberIds is null))
        {
            throw new JsonException("The guild authorization snapshot has missing members or roles.");
        }
    }
}
