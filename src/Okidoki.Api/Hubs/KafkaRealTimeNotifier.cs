using Okidoki.App.Contracts;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;
using Okidoki.Kafka;
using Okidoki.Kafka.Outbox;

namespace Okidoki.Api.Hubs;

public sealed class KafkaRealTimeNotifier : IRealTimeNotifier
{
    private readonly IRealTimeEnvelopeProducer producer;
    private readonly IRealTimeRecipientSource recipients;
    private readonly IGuildAuthorizationService authorization;
    private readonly AppDbContext? context;

    public KafkaRealTimeNotifier(
        IRealTimeEnvelopeProducer producer,
        IRealTimeRecipientSource recipients,
        IGuildAuthorizationService authorization)
    {
        this.producer = producer;
        this.recipients = recipients;
        this.authorization = authorization;
    }

    public KafkaRealTimeNotifier(
        IRealTimeEnvelopeProducer producer,
        IRealTimeRecipientSource recipients,
        IGuildAuthorizationService authorization,
        AppDbContext context) : this(producer, recipients, authorization)
    {
        this.context = context;
    }

    public Task AddMessageAsync(
        long channelId,
        ChatMessage message,
        CancellationToken cancellationToken = default)
    {
        if (message.ChannelId != channelId)
            throw new InvalidOperationException("The message does not belong to the notification channel.");
        return PublishChannelAsync(
            channelId,
            RealTimeEventTypes.AddMessage,
            ChatMessageMapper.ToDto(message),
            cancellationToken);
    }

    public Task EditMessageAsync(
        long channelId,
        ChatMessage message,
        CancellationToken cancellationToken = default)
    {
        if (message.ChannelId != channelId)
            throw new InvalidOperationException("The message does not belong to the notification channel.");
        return PublishChannelAsync(
            channelId,
            RealTimeEventTypes.EditMessage,
            ChatMessageMapper.ToDto(message),
            cancellationToken);
    }

    public Task DeleteMessageAsync(
        long channelId,
        long messageId,
        CancellationToken cancellationToken = default) =>
        PublishChannelAsync(
            channelId,
            RealTimeEventTypes.DeleteMessage,
            messageId,
            cancellationToken);

    public Task FriendRequestSentAsync(
        long targetUserId,
        User userProfile,
        CancellationToken cancellationToken = default) =>
        PublishAsync(
            RealTimeEventTypes.FriendRequest,
            [targetUserId],
            UserProfileMapper.ToDto(userProfile),
            cancellationToken);

    public Task FriendRequestRevokedAsync(
        long targetUserId,
        long senderId,
        CancellationToken cancellationToken = default) =>
        PublishAsync(
            RealTimeEventTypes.FriendRequestRevoked,
            [targetUserId],
            senderId,
            cancellationToken);

    public Task FriendAddedAsync(
        long userId,
        User friend,
        DateTime createdAt,
        CancellationToken cancellationToken = default) =>
        PublishAsync(
            RealTimeEventTypes.FriendAdded,
            [userId],
            FriendMapper.ToDto(friend, createdAt),
            cancellationToken);

    public Task JoinGuildAsync(
        long userId,
        Guild guild,
        CancellationToken cancellationToken = default) =>
        PublishAsync(
            RealTimeEventTypes.JoinGuild,
            [userId],
            GuildMapper.ToDto(guild),
            cancellationToken);

    public Task LeaveGuildAsync(
        long userId,
        long guildId,
        CancellationToken cancellationToken = default) =>
        PublishAsync(
            RealTimeEventTypes.LeaveGuild,
            [userId],
            guildId,
            cancellationToken);

    public Task AddChannelAsync(
        long guildId,
        GuildChannel channel,
        CancellationToken cancellationToken = default) =>
        PublishGuildAsync(
            guildId,
            RealTimeEventTypes.AddChannel,
            GuildMapper.ToDto(channel),
            cancellationToken);

    public Task RemoveChannelAsync(
        long guildId,
        long channelId,
        CancellationToken cancellationToken = default) =>
        PublishGuildAsync(
            guildId,
            RealTimeEventTypes.RemoveChannel,
            new RemovedChannelPayload(guildId, channelId),
            cancellationToken);

    public Task TypingAsync(
        long channelId,
        long userId,
        DateTime dateTime,
        CancellationToken cancellationToken = default) =>
        PublishChannelAsync(
            channelId,
            RealTimeEventTypes.Typing,
            new TypingPayload(channelId, userId, dateTime),
            cancellationToken,
            durable: false);

    public Task GuildProfileChangedAsync(
        long guildId,
        GuildProfile guildProfile,
        CancellationToken cancellationToken = default) =>
        PublishGuildAsync(
            guildId,
            RealTimeEventTypes.GuildProfileChanged,
            GuildMapper.ToDto(guildProfile),
            cancellationToken);

    public async Task UserProfileChangedAsync(
        User userProfile,
        CancellationToken cancellationToken = default)
    {
        var knownUsers = await recipients.GetKnownUserIdsAsync(userProfile.Id, cancellationToken);
        await PublishAsync(
            RealTimeEventTypes.UserProfileChanged,
            knownUsers,
            UserProfileMapper.ToDto(userProfile),
            cancellationToken);
    }

    public async Task UserOnlineStateChangedAsync(
        long userId,
        UserOnlineState state,
        CancellationToken cancellationToken = default)
    {
        var knownUsers = await recipients.GetKnownUserIdsAsync(userId, cancellationToken);
        await PublishAsync(
            RealTimeEventTypes.UserOnlineStateChanged,
            knownUsers,
            new UserPresencePayload(userId, state),
            cancellationToken,
            durable: false);
    }

    private async Task PublishChannelAsync<TPayload>(
        long channelId,
        string eventType,
        TPayload payload,
        CancellationToken cancellationToken,
        bool durable = true)
    {
        var guildId = await recipients.GetGuildIdForChannelAsync(channelId, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Channel {channelId} does not exist; the real-time event cannot be routed.");
        var members = await recipients.GetGuildMemberIdsAsync(guildId, cancellationToken);
        var authorized = await authorization.GetAuthorizedUsersAsync(
            guildId,
            members,
            GuildPermissions.ReadContent,
            cancellationToken);
        await PublishAsync(eventType, authorized, payload, cancellationToken, durable);
    }

    private async Task PublishGuildAsync<TPayload>(
        long guildId,
        string eventType,
        TPayload payload,
        CancellationToken cancellationToken)
    {
        var members = await recipients.GetGuildMemberIdsAsync(guildId, cancellationToken);
        await PublishAsync(eventType, members, payload, cancellationToken);
    }

    private async Task PublishAsync<TPayload>(
        string eventType,
        IEnumerable<long> recipientIds,
        TPayload payload,
        CancellationToken cancellationToken,
        bool durable = true)
    {
        var dispatch = RealTimeDispatchEvent.Create(eventType, recipientIds, payload);
        var envelope = RealTimeEnvelope<RealTimeDispatchEvent>.Create(eventType, dispatch);
        if (!durable || context is null)
        {
            await producer.PublishAsync(envelope, cancellationToken);
            return;
        }

        context.KafkaOutbox.Add(KafkaOutboxMessage.FromEnvelope(envelope));
        await context.SaveChangesAsync(cancellationToken);
    }
}
