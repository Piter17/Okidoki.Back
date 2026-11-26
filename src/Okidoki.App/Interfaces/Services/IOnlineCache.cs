using Okidoki.App.Services;

namespace Okidoki.App.Interfaces.Services;

public interface IOnlineCache : IReadOnlineCache
{
    Task FullInitAsync(HashSet<UserCacheEntry> users, HashSet<GuildCacheEntry> guilds, CancellationToken cancellationToken);
    void AddUserToGuild(long guildId, long userId);
    void RemoveUserFromGuild(long guildId, long userId);
    void AddFriends(long userId, long friendId);
    void AddChannel(long guildId, long channelId);
    void AddRole(GuildRole role);
    void RemoveRole(long guildId, long roleId);
    /// <returns>False if the guild or role is not cached; otherwise true, including if the user was already present.</returns>
    bool AddUserToRole(long guildId, long roleId, long userId);
    /// <returns>False if the guild or role is not cached; otherwise true, including if the user was already absent.</returns>
    bool RemoveUserFromRole(long guildId, long roleId, long userId);
    void RemoveChannel(long guildId, long channelId);
    Task InitUserAsync(UserCacheEntry user);
    Task InitGuildAsync(GuildCacheEntry guild);
    IReadOnlySet<string> GetAllListenersForGuild(long guildId);
    IReadOnlySet<string> GetAllListenersForUser(long userId);
    OnlineCacheDump Dump();
}

public interface IReadOnlineCache
{
    IReadOnlySet<long> GetUserGuilds(long userId);
    IReadOnlySet<long> GetGuildUsers(long guildId);
    IReadOnlySet<long> GetChannelUsers(long channelId);
    IReadOnlySet<long> GetAllKnownUsers(long userId);
    GuildCacheEntry? GetGuildByChannelId(long channelId);

}