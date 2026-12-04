using Okidoki.App.Exceptions;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Authorization;

namespace Okidoki.App.Services;

public sealed class GuildAuthorizationService(
    IGuildAuthorizationDataSource sqlDataSource,
    IGuildAuthorizationDataSource cachedDataSource
) : IGuildAuthorizationService
{
    private const GuildPermissions CachedPermissions =
        GuildPermissions.ReadContent
        | GuildPermissions.SendMessages
        | GuildPermissions.SendAttachments
        | GuildPermissions.PingEveryone;

    public async Task EnsurePermissionAsync(
        long userId,
        long guildId,
        GuildPermissions permission,
        CancellationToken cancellationToken = default
    )
    {
        var dataSource = GetDataSource(permission);
        var authorization = await dataSource.GetAsync(userId, guildId, cancellationToken);
        if (authorization is null || !authorization.IsMember)
        {
            throw new UnauthorizedAccessException("The user is not a member of this guild.");
        }

        if (!HasPermission(authorization, userId, permission))
        {
            throw new GuildPermissionDeniedException(permission);
        }
    }

    public async Task<IReadOnlyList<long>> GetAuthorizedUsersAsync(
        long guildId,
        IReadOnlyCollection<long> userIds,
        GuildPermissions permission,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (userIds.Count == 0)
            return [];

        var members = await GetDataSource(permission)
            .GetGuildMembersAsync(guildId, cancellationToken);
        return userIds
            .Distinct()
            .Where(userId =>
                members.TryGetValue(userId, out var member)
                && member.IsMember
                && HasPermission(member, userId, permission)
            )
            .ToArray();
    }

    private IGuildAuthorizationDataSource GetDataSource(GuildPermissions permission) =>
        permission != GuildPermissions.None
        && (permission & ~CachedPermissions) == GuildPermissions.None
            ? cachedDataSource
            : sqlDataSource;

    private static bool HasPermission(
        GuildAuthorizationData authorization,
        long userId,
        GuildPermissions permission
    ) =>
        authorization.OwnerId == userId
        || (authorization.Permissions & GuildPermissions.Admin) != GuildPermissions.None
        || (authorization.Permissions & permission) == permission;
}

