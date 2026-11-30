namespace Okidoki.Api.Hubs;

public interface IRealTimeClient
{
    Task AddMessage(ChatMessageDto message, CancellationToken cancellationToken);
    Task EditMessage(ChatMessageDto modified);
    Task DeleteMessage(long id);
    /// <summary>Only the first request in a direction is reported; reopening does not emit another event.</summary>
    Task FriendRequest(UserProfileDto userProfile);
    /// <summary>Removes the pending incoming request from this sender.</summary>
    Task FriendRequestRevoked(long senderId);
    /// <summary>Sent to both participants after explicit or reciprocal acceptance. Clears pending requests for this friend.</summary>
    Task FriendAdded(FriendDto friend);
    Task JoinGuild(GuildDto guild);
    Task LeaveGuild(long guildId);
    Task AddedChannel(GuildChannelDto channel);
    Task RemovedChannel(long guildId, long channelId);
    Task Typing(long channelId, long userId, DateTime dateTime);
    Task UserOnlineStateChanged(long userId, UserOnlineState state, CancellationToken cancellationToken);
    Task UpdatedProfile(UserProfileDto profile, CancellationToken cancellationToken);
    Task UpdatedGuildProfile(GuildProfileDto profile, CancellationToken cancellationToken);
}