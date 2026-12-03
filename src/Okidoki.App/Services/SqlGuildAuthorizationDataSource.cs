using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Authorization;

namespace Okidoki.App.Services;

public sealed class SqlGuildAuthorizationDataSource(IGuildRepository guildRepository)
    : IGuildAuthorizationDataSource
{
    public async Task<GuildAuthorizationData?> GetAsync(
        long userId,
        long guildId,
        CancellationToken cancellationToken = default)
    {
        var membership = await guildRepository.GetMembershipAsync(userId, guildId, cancellationToken);
        if (membership is null)
            return null;

        return ToAuthorizationData(membership);
    }

    public async Task<IReadOnlyDictionary<long, GuildAuthorizationData>> GetGuildMembersAsync(
        long guildId,
        CancellationToken cancellationToken = default)
    {
        var memberships = await guildRepository.GetMembershipsAsync(guildId, cancellationToken);
        return memberships.ToDictionary(membership => membership.UserId, ToAuthorizationData);
    }

    private static GuildAuthorizationData ToAuthorizationData(GuildMembership membership)
    {
        var permissions = membership.Roles.Aggregate(
            membership.Guild.Roles.Single(role => role.IsEveryone).Permissions,
            (current, role) => current | (GuildPermissions)role.Permissions);

        return new GuildAuthorizationData(membership.Guild.OwnerId, true, permissions);
    }
}
