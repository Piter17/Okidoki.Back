using Okidoki.Domain.Authorization;

namespace Okidoki.App.Interfaces.Services;

public interface IGuildAuthorizationService
{
    Task EnsurePermissionAsync(
        long userId,
        long guildId,
        GuildPermissions permission,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> GetAuthorizedUsersAsync(
        long guildId,
        IReadOnlyCollection<long> userIds,
        GuildPermissions permission,
        CancellationToken cancellationToken = default);
}
