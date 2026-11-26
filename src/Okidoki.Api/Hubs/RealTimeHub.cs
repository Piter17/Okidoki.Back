using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;
using Microsoft.AspNetCore.SignalR;
using Okidoki.Api.Extensions;
using Okidoki.App.Contracts;
using Okidoki.App.Exceptions;
using Okidoki.App.Infrastructure.Commands.Channel;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.Domain.Authorization;

namespace Okidoki.Api.Hubs;

public class RealTimeHub(
    IUserPresence userPresence,
    IUserRepository userRepository,
    IOnlineCache onlineCache,
    IRealTimeNotifier realTimeNotifier,
    IGuildAuthorizationService authorization,
    ICommandMediator commands) : Hub<IRealTimeClient>
{
    public async Task<ChatMessageDto> SendMessage(long channelId, string? content)
    {
        if (content is null)
            throw new HubException("Message content is required.");

        try
        {
            return await commands.SendAsync(
                new PostMessageCommand(channelId, content), Context.ConnectionAborted);
        }
        catch (LiteBusMessageDeniedException)
        {
            throw new HubException("You do not have permission to send messages to this channel.");
        }
    }

    public async Task Typing(long channelId)
    {
        var guild = onlineCache.GetGuildByChannelId(channelId)
            ?? throw new HubException("You do not have permission to send typing notifications to this channel.");
        var userId = Context.UserId;
        try
        {
            await authorization.EnsurePermissionAsync(userId, guild.GuildId, GuildPermissions.SendMessages, Context.ConnectionAborted);
        }
        catch (GuildPermissionDeniedException)
        {
            throw new HubException("You do not have permission to send typing notifications to this channel.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new HubException("You do not have permission to send typing notifications to this channel.");
        }

        await realTimeNotifier.TypingAsync(channelId, userId, DateTime.UtcNow, Context.ConnectionAborted);
    }

    public override async Task OnConnectedAsync()
    {
        var userId = Context.UserId;
        var wasOffline = userPresence.GetConnections(userId).Count == 0;
        userPresence.Add(userId, Context.ConnectionId);

        var user = await userRepository.GetCacheAsync(userId);
        await onlineCache.InitUserAsync(user);

        if (wasOffline)
        {
            await realTimeNotifier.UserOnlineStateChangedAsync(userId, UserOnlineState.Online);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var wasOnline = userPresence.GetConnections(Context.UserId).Count > 0;
        userPresence.Remove(Context.UserId, Context.ConnectionId);

        if (wasOnline && userPresence.GetConnections(Context.UserId).Count == 0)
        {
            await realTimeNotifier.UserOnlineStateChangedAsync(Context.UserId, UserOnlineState.Offline);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
