using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Okidoki.Api.Hubs;
using Okidoki.App.Contracts;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Kafka;

namespace Okidoki.Api.Tests.Tests.Unit.Messaging;

public sealed class SignalRNotificationUnitTests
{
    [Fact]
    public async Task FriendNotificationsPublishTypedRecipientEnvelope()
    {
        var producer = new RecordingRealTimeEnvelopeProducer();
        var notifier = new KafkaRealTimeNotifier(
            producer,
            new TestRecipientSource(),
            new GuildAuthorizationService(new BatchSource(), new BatchSource()));
        var friend = new User { Id = 20, Username = "friend", Nickname = "nickname" };

        await notifier.FriendRequestSentAsync(10, friend);

        producer.Last.EventType.Should().Be(RealTimeEventTypes.FriendRequest);
        producer.Last.Payload.RecipientIds.Should().Equal(10L);
        producer.Last.Payload.GetPayload<UserProfileDto>().Id.Value.Should().Be(friend.Id);
    }

    [Fact]
    public async Task ChannelNotificationsResolveCurrentSqlCandidatesAndAuthorizationOnce()
    {
        var producer = new RecordingRealTimeEnvelopeProducer();
        var source = new BatchSource();
        var notifier = new KafkaRealTimeNotifier(
            producer,
            new TestRecipientSource(),
            new GuildAuthorizationService(source, source));
        var message = new ChatMessage
        {
            Id = 42,
            ChannelId = 10,
            SenderId = 1,
            Content = "private",
        };

        await notifier.AddMessageAsync(10, message);

        producer.Last.Payload.RecipientIds.Should().Equal(1L, 2L);
        source.BatchReads.Should().Be(1);
        source.Fail = true;
        await notifier.Invoking(x => x.EditMessageAsync(10, message))
            .Should().ThrowAsync<InvalidOperationException>();
        producer.EventCount.Should().Be(1);
    }

    [Fact]
    public async Task DispatcherSendsOnlyToEnvelopeRecipientsAndDeduplicatesEventId()
    {
        var hub = new RecordingHubContext();
        var dispatcher = new SignalRRealTimeDispatcher(hub);
        var dispatch = RealTimeDispatchEvent.Create(
            RealTimeEventTypes.AddMessage,
            [10L, 11L],
            new ChatMessageDto
            {
                Id = 42,
                GuildChannelId = 5,
                SenderId = 10,
                Content = "hello",
                SendTime = DateTime.UtcNow,
            });
        var envelope = RealTimeEnvelope<RealTimeDispatchEvent>.Create(
            RealTimeEventTypes.AddMessage,
            dispatch);
        var metadata = new RealTimeMessageMetadata("test", 0, 0, envelope.EventId.ToString(), null);

        await dispatcher.HandleAsync(envelope, metadata);
        await dispatcher.HandleAsync(envelope, metadata);

        hub.LastUsers.Should().Equal(10L, 11L);
        hub.LastEvent.Should().Be("add");
        hub.EventCount.Should().Be(1);
    }

    private sealed class TestRecipientSource : IRealTimeRecipientSource
    {
        public Task<long?> GetGuildIdForChannelAsync(
            long channelId, CancellationToken cancellationToken = default) =>
            Task.FromResult<long?>(channelId == 10 ? 5 : null);
        public Task<IReadOnlyList<long>> GetGuildMemberIdsAsync(
            long guildId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<long>>([1, 2, 3]);
        public Task<IReadOnlyList<long>> GetKnownUserIdsAsync(
            long userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<long>>([userId]);
    }

    private sealed class BatchSource : IGuildAuthorizationDataSource
    {
        public int BatchReads { get; private set; }
        public bool Fail { get; set; }

        public Task<GuildAuthorizationData?> GetAsync(
            long userId, long guildId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, GuildAuthorizationData>> GetGuildMembersAsync(
            long guildId, CancellationToken cancellationToken = default)
        {
            BatchReads++;
            if (Fail)
                throw new InvalidOperationException("Authorization unavailable");
            IReadOnlyDictionary<long, GuildAuthorizationData> members =
                new Dictionary<long, GuildAuthorizationData>
                {
                    [1] = new(1, true, GuildPermissions.None),
                    [2] = new(1, true, GuildPermissions.ReadContent),
                    [3] = new(1, true, GuildPermissions.SendMessages),
                };
            return Task.FromResult(members);
        }
    }
}

internal sealed class TestHubCallerContext(long userId, CancellationToken cancellationToken)
    : HubCallerContext
{
    public long UserId { get; set; } = userId;
    public override string ConnectionId => "test-connection";
    public override string? UserIdentifier => UserId.ToString();
    public override ClaimsPrincipal? User => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, UserId.ToString())], "test"));
    public override IDictionary<object, object?> Items { get; } =
        new Dictionary<object, object?>();
    public override IFeatureCollection Features { get; } = new FeatureCollection();
    public override CancellationToken ConnectionAborted => cancellationToken;
    public override void Abort() { }
}

internal sealed class RecordingHubContext
    : IHubContext<RealTimeHub, IRealTimeClient>,
      IHubClients<IRealTimeClient>,
      IRealTimeClient
{
    private IReadOnlyList<long> selectedUsers = [];
    public IReadOnlyList<long> LastUsers { get; private set; } = [];
    public string? LastEvent { get; private set; }
    public object? LastPayload { get; private set; }
    public int EventCount { get; private set; }

    public IHubClients<IRealTimeClient> Clients => this;
    public IGroupManager Groups => throw new NotSupportedException();
    public IRealTimeClient All => throw new NotSupportedException();
    public IRealTimeClient AllExcept(IReadOnlyList<string> excludedConnectionIds) =>
        throw new NotSupportedException();
    public IRealTimeClient Client(string connectionId) =>
        throw new NotSupportedException();
    IRealTimeClient IHubClients<IRealTimeClient>.Clients(
        IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
    public IRealTimeClient Group(string groupName) =>
        throw new NotSupportedException();
    public IRealTimeClient GroupExcept(
        string groupName, IReadOnlyList<string> excludedConnectionIds) =>
        throw new NotSupportedException();
    IRealTimeClient IHubClients<IRealTimeClient>.Groups(
        IReadOnlyList<string> groupNames) => throw new NotSupportedException();
    public IRealTimeClient User(string userId) =>
        throw new NotSupportedException();
    public IRealTimeClient Users(IReadOnlyList<string> userIds)
    {
        selectedUsers = userIds.Select(long.Parse).ToArray();
        return this;
    }

    private Task Record(string name, object? payload = null)
    {
        LastEvent = name;
        LastPayload = payload;
        LastUsers = selectedUsers;
        EventCount++;
        return Task.CompletedTask;
    }

    public Task AddMessage(ChatMessageDto message, CancellationToken cancellationToken) =>
        Record("add", message);
    public Task EditMessage(ChatMessageDto modified) => Record("edit", modified);
    public Task DeleteMessage(long id) => Record("delete", id);
    public Task Typing(long channelId, long userId, DateTime dateTime) =>
        Record("typing", new TypingPayload(channelId, userId, dateTime));
    public Task FriendRequest(UserProfileDto userProfile) =>
        Record("friend-request", userProfile);
    public Task FriendRequestRevoked(long senderId) =>
        Record("friend-request-revoked", senderId);
    public Task FriendAdded(FriendDto friend) => Record("friend-added", friend);
    public Task JoinGuild(GuildDto guild) => Record("join-guild", guild);
    public Task LeaveGuild(long guildId) => Record("leave-guild", guildId);
    public Task AddedChannel(GuildChannelDto channel) =>
        Record("channel-added", channel);
    public Task RemovedChannel(long guildId, long channelId) =>
        Record("channel-removed", new RemovedChannelPayload(guildId, channelId));
    public Task UserOnlineStateChanged(
        long userId, UserOnlineState state, CancellationToken cancellationToken) =>
        Record("presence", new UserPresencePayload(userId, state));
    public Task UpdatedProfile(
        UserProfileDto profile, CancellationToken cancellationToken) =>
        Record("profile", profile);
    public Task UpdatedGuildProfile(
        GuildProfileDto profile, CancellationToken cancellationToken) =>
        Record("guild-profile", profile);
}
