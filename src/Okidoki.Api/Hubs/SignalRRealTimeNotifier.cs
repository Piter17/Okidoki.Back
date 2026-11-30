using Microsoft.AspNetCore.SignalR;
using Okidoki.App.Contracts;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Mapping;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Hubs;

public sealed class SignalRRealTimeNotifier(
    IHubContext<RealTimeHub, IRealTimeClient> hubContext,
    IOnlineCache onlineCache,
    IGuildAuthorizationService authorization)
    : IRealTimeNotifier
{
    private IRealTimeClient GuildClient(long guildId)
    {
        var users = onlineCache.GetGuildUsers(guildId).Select(x => x.ToString());
        return hubContext.Clients.Users(users);
    }

    private async Task<IRealTimeClient> ChannelClientAsync(long channelId, CancellationToken cancellationToken)
    {
        var guild = onlineCache.GetGuildByChannelId(channelId)
            ?? throw new InvalidOperationException($"Channel {channelId} is not present in the guild cache.");
        var candidates = onlineCache.GetChannelUsers(channelId);
        var users = await authorization.GetAuthorizedUsersAsync(
            guild.GuildId, candidates, GuildPermissions.ReadContent, cancellationToken);
        return hubContext.Clients.Users(users.Select(userId => userId.ToString()));
    }

    // Client for users that are friends or are on the same guilds
    private IRealTimeClient KnownUsersClient(long userId)
    {
        var users = onlineCache.GetAllKnownUsers(userId).Select(x => x.ToString());
        return hubContext.Clients.Users(users);
    }

    private IRealTimeClient SingleUserClient(long userId)
    {
        var user = userId.ToString();
        return hubContext.Clients.Users(user);
    }

    public async Task AddMessageAsync(
        long channelId,
        ChatMessage message,
        CancellationToken cancellationToken = default)
    {
        if (message.ChannelId != channelId)
            throw new InvalidOperationException("The message does not belong to the notification channel.");
        var clients = await ChannelClientAsync(channelId, cancellationToken);
        await clients.AddMessage(ChatMessageMapper.ToDto(message), cancellationToken);
    }

    public async Task EditMessageAsync(
        long channelId,
        ChatMessage message,
        CancellationToken cancellationToken = default)
    {
        if (message.ChannelId != channelId)
            throw new InvalidOperationException("The message does not belong to the notification channel.");
        var clients = await ChannelClientAsync(channelId, cancellationToken);
        await clients.EditMessage(ChatMessageMapper.ToDto(message));
    }

    public async Task DeleteMessageAsync(
        long channelId,
        long messageId,
        CancellationToken cancellationToken = default)
    {
        var clients = await ChannelClientAsync(channelId, cancellationToken);
        await clients.DeleteMessage(messageId);
    }

    public Task FriendRequestSentAsync(
        long targetUserId,
        User userProfile,
        CancellationToken cancellationToken = default)
            => SingleUserClient(targetUserId)
                .FriendRequest(UserProfileMapper.ToDto(userProfile));

    public Task FriendRequestRevokedAsync(
        long targetUserId,
        long senderId,
        CancellationToken cancellationToken = default)
            => SingleUserClient(targetUserId).FriendRequestRevoked(senderId);

    public Task FriendAddedAsync(
        long userId,
        User friend,
        DateTime createdAt,
        CancellationToken cancellationToken = default)
            => SingleUserClient(userId).FriendAdded(FriendMapper.ToDto(friend, createdAt));

    public Task JoinGuildAsync(
        long userId,
        Guild guild,
        CancellationToken cancellationToken = default)
            => SingleUserClient(userId).JoinGuild(GuildMapper.ToDto(guild));

    public Task LeaveGuildAsync(
        long userId,
        long guildId,
        CancellationToken cancellationToken = default)
            => SingleUserClient(userId).LeaveGuild(guildId);

    public Task AddChannelAsync(
        long guildId,
        GuildChannel channel,
        CancellationToken cancellationToken = default)
            => GuildClient(guildId).AddedChannel(GuildMapper.ToDto(channel));

    public Task RemoveChannelAsync(
        long guildId,
        long channelId,
        CancellationToken cancellationToken = default)
            => GuildClient(guildId).RemovedChannel(guildId, channelId);

    public async Task TypingAsync(
        long channelId,
        long userId,
        DateTime dateTime,
        CancellationToken cancellationToken = default)
    {
        var clients = await ChannelClientAsync(channelId, cancellationToken);
        await clients.Typing(channelId, userId, dateTime);
    }

    public Task GuildProfileChangedAsync(
        long guildId,
        GuildProfile guildProfile,
        CancellationToken cancellationToken = default)
            => GuildClient(guildId)
                .UpdatedGuildProfile(GuildMapper.ToDto(guildProfile), cancellationToken);

    public Task UserProfileChangedAsync(
        User userProfile,
        CancellationToken cancellationToken = default)
            => KnownUsersClient(userProfile.Id)
                .UpdatedProfile(UserProfileMapper.ToDto(userProfile), cancellationToken);

    public Task UserOnlineStateChangedAsync(
        long userId,
        UserOnlineState state,
        CancellationToken cancellationToken = default)
            => KnownUsersClient(userId)
                .UserOnlineStateChanged(userId, state, cancellationToken);
}

