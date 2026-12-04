using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Okidoki.App.Contracts;
using Okidoki.Kafka;

namespace Okidoki.Api.Hubs;

public sealed class SignalRRealTimeDispatcher(
    IHubContext<RealTimeHub, IRealTimeClient> hubContext)
    : IRealTimeEnvelopeHandler<RealTimeDispatchEvent>
{
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> dispatched = new();

    public async Task HandleAsync(
        RealTimeEnvelope<RealTimeDispatchEvent> envelope,
        RealTimeMessageMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        var dispatch = envelope.Payload;
        var now = DateTimeOffset.UtcNow;
        foreach (var item in dispatched)
        {
            if (item.Value < now.AddMinutes(-10))
                dispatched.TryRemove(item.Key, out _);
        }
        if (!dispatched.TryAdd(envelope.EventId, now))
            return;

        if (!string.Equals(dispatch.EventType, envelope.EventType, StringComparison.Ordinal))
            throw new InvalidRealTimeEnvelopeException(
                $"Envelope type {envelope.EventType} does not match dispatch type {dispatch.EventType}.");
        if (dispatch.RecipientIds is null || dispatch.RecipientIds.Count == 0)
            return;

        var clients = hubContext.Clients.Users(
            dispatch.RecipientIds.Distinct().Select(id => id.ToString()).ToArray());

        switch (dispatch.EventType)
        {
            case RealTimeEventTypes.AddMessage:
                await clients.AddMessage(
                    dispatch.GetPayload<ChatMessageDto>(),
                    cancellationToken);
                break;
            case RealTimeEventTypes.EditMessage:
                await clients.EditMessage(dispatch.GetPayload<ChatMessageDto>());
                break;
            case RealTimeEventTypes.DeleteMessage:
                await clients.DeleteMessage(dispatch.GetPayload<long>());
                break;
            case RealTimeEventTypes.FriendRequest:
                await clients.FriendRequest(dispatch.GetPayload<UserProfileDto>());
                break;
            case RealTimeEventTypes.FriendRequestRevoked:
                await clients.FriendRequestRevoked(dispatch.GetPayload<long>());
                break;
            case RealTimeEventTypes.FriendAdded:
                await clients.FriendAdded(dispatch.GetPayload<FriendDto>());
                break;
            case RealTimeEventTypes.JoinGuild:
                await clients.JoinGuild(dispatch.GetPayload<GuildDto>());
                break;
            case RealTimeEventTypes.LeaveGuild:
                await clients.LeaveGuild(dispatch.GetPayload<long>());
                break;
            case RealTimeEventTypes.AddChannel:
                await clients.AddedChannel(dispatch.GetPayload<GuildChannelDto>());
                break;
            case RealTimeEventTypes.RemoveChannel:
                var removed = dispatch.GetPayload<RemovedChannelPayload>();
                await clients.RemovedChannel(removed.GuildId, removed.ChannelId);
                break;
            case RealTimeEventTypes.Typing:
                var typing = dispatch.GetPayload<TypingPayload>();
                await clients.Typing(typing.ChannelId, typing.UserId, typing.DateTime);
                break;
            case RealTimeEventTypes.GuildProfileChanged:
                await clients.UpdatedGuildProfile(
                    dispatch.GetPayload<GuildProfileDto>(),
                    cancellationToken);
                break;
            case RealTimeEventTypes.UserProfileChanged:
                await clients.UpdatedProfile(
                    dispatch.GetPayload<UserProfileDto>(),
                    cancellationToken);
                break;
            case RealTimeEventTypes.UserOnlineStateChanged:
                var presence = dispatch.GetPayload<UserPresencePayload>();
                await clients.UserOnlineStateChanged(
                    presence.UserId,
                    presence.State,
                    cancellationToken);
                break;
            default:
                throw new InvalidRealTimeEnvelopeException(
                    $"Unsupported real-time event type {dispatch.EventType}.");
        }
    }
}
