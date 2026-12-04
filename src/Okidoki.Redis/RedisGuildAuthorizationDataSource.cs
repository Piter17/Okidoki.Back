using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Authorization;

namespace Okidoki.Redis;

public sealed class RedisGuildAuthorizationDataSource(
    RedisGuildAuthorizationStore store,
    GuildAuthorizationMetrics metrics) : IGuildAuthorizationDataSource
{
    public async Task<GuildAuthorizationData?> GetAsync(
        long userId,
        long guildId,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await GetSnapshotAsync(guildId, cancellationToken);
        if (!snapshot.MemberIds.Contains(userId))
            return null;

        var permissions = snapshot.Roles
            .Where(role => role.MemberIds.Contains(userId))
            .Aggregate(snapshot.EveryonePermissions, (current, role) => current | role.Permissions);

        return new GuildAuthorizationData(
            snapshot.OwnerId,
            true,
            permissions);
    }

    public async Task<IReadOnlyDictionary<long, GuildAuthorizationData>> GetGuildMembersAsync(
        long guildId,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await GetSnapshotAsync(guildId, cancellationToken);
        var members = snapshot.MemberIds.ToDictionary(
            userId => userId,
            _ => new GuildAuthorizationData(snapshot.OwnerId, true, snapshot.EveryonePermissions));

        foreach (var role in snapshot.Roles)
        {
            foreach (var userId in role.MemberIds)
            {
                if (members.TryGetValue(userId, out var member))
                    members[userId] = member with { Permissions = member.Permissions | role.Permissions };
            }
        }

        return members;
    }

    private async Task<GuildAuthorizationSnapshot> GetSnapshotAsync(long guildId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GuildAuthorizationSnapshot? snapshot;
        try
        {
            snapshot = await store.GetAsync(guildId);
        }
        catch (Exception)
        {
            metrics.RecordSnapshotReadError();
            throw;
        }
        cancellationToken.ThrowIfCancellationRequested();

        if (snapshot is null)
        {
            metrics.RecordSnapshotMissing();
            throw new InvalidOperationException(
                $"No Redis authorization snapshot exists for guild {guildId}.");
        }

        return snapshot;
    }
}
