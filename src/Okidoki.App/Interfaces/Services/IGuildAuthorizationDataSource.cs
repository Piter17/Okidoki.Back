using Okidoki.Domain.Authorization;

namespace Okidoki.App.Interfaces.Services;

public interface IGuildAuthorizationDataSource
{
    Task<GuildAuthorizationData?> GetAsync(
        long userId,
        long guildId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<long, GuildAuthorizationData>> GetGuildMembersAsync(
        long guildId,
        CancellationToken cancellationToken = default);
}

public sealed record GuildAuthorizationData(
    long OwnerId,
    bool IsMember,
    GuildPermissions Permissions);
