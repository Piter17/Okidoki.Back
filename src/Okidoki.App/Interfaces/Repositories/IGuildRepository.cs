using Okidoki.App.Services;
using Okidoki.Domain.Entities;

namespace Okidoki.App.Interfaces.Repositories;

public interface IGuildRepository
{
    IQueryable<Guild> GuildsForUser(long userId);
    Task<IReadOnlyList<long>> GetIdsForUserAsync(long userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<User>> GetUserListAsync(long guildId, CancellationToken cancellationToken = default);
    Task<HashSet<GuildCacheEntry>> GetCacheAsync(CancellationToken cancellationToken = default);
    Task<GuildCacheEntry> GetCacheAsync(long guildId, CancellationToken cancellationToken = default);
    Task<bool> IsMemberAsync(long userId, long guildId, CancellationToken cancellationToken = default);
    Task<GuildMembership?> GetMembershipAsync(long userId, long guildId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GuildMembership>> GetMembershipsAsync(long guildId, CancellationToken cancellationToken = default);
    Task<Guild?> GetByIdAsync(long guildId, CancellationToken cancellationToken = default);
    Task<List<GuildProfile>> GetForUserAsync(long userId, CancellationToken cancellationToken = default);
    Task AddAsync(Guild guild, CancellationToken cancellationToken = default);
    Task AddChannelAsync(GuildChannel channel, CancellationToken cancellationToken = default);
    Task<GuildChannel?> GetChannelAsync(long guildId, long channelId, CancellationToken cancellationToken);
    void RemoveChannel(GuildChannel channel);
    Task AddMembershipAsync(GuildMembership membership, CancellationToken cancellationToken = default);
    void RemoveMembership(GuildMembership member);
    Task<GuildProfile?> GetProfileAsync(long guildId, CancellationToken cancellationToken = default);

}
