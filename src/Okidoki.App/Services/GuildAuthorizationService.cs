using Okidoki.App.Exceptions;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Authorization;

namespace Okidoki.App.Services;

public sealed class GuildAuthorizationService(IGuildRepository guildRepository) : IGuildAuthorizationService
{
    public async Task EnsurePermissionAsync(
        long userId,
        long guildId,
        Permissions permission,
        CancellationToken cancellationToken = default)
    {
        var membership = await guildRepository.GetMembershipAsync(userId, guildId, cancellationToken);
        if (membership is null)
        {
            throw new UnauthorizedAccessException("The user is not a member of this guild.");
        }

        if (membership.Guild.OwnerId == userId)
        {
            return;
        }

        var permissions = membership.Roles.Aggregate(
            Permissions.None,
            (current, role) => current | (Permissions)role.Permissions);

        if ((permissions & permission) != permission)
        {
            throw new GuildPermissionDeniedException(permission);
        }
    }
<<<<<<< Updated upstream
=======

    public async Task<IReadOnlyList<long>> GetAuthorizedUsersAsync(
        long guildId,
        IReadOnlyCollection<long> userIds,
        GuildPermissions permission,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (userIds.Count == 0)
            return [];

        var members = await GetDataSource(permission).GetGuildMembersAsync(guildId, cancellationToken);
        return userIds.Distinct()
            .Where(userId => members.TryGetValue(userId, out var member)
                && member.IsMember && HasPermission(member, userId, permission))
            .ToArray();
    }

    private IGuildAuthorizationDataSource GetDataSource(GuildPermissions permission) =>
        permission != GuildPermissions.None && (permission & ~CachedPermissions) == GuildPermissions.None
            ? cachedDataSource
            : sqlDataSource;

    private static bool HasPermission(GuildAuthorizationData authorization, long userId, GuildPermissions permission) =>
        authorization.OwnerId == userId
        || (authorization.Permissions & GuildPermissions.Admin) != GuildPermissions.None
        || (authorization.Permissions & permission) == permission;
>>>>>>> Stashed changes
}
