using Okidoki.App.Services;

namespace Okidoki.App.Interfaces.Services;

public interface IUserContext
{
    long UserId { get; set; }
}

public interface IGuildContext : IUserContext
{
    long GuildId { get; set; }
    long? ChannelId { get; set; }
    GuildCacheEntry GuildCache { get; set; }
    HashSet<long>? Roles { get; set; }
}