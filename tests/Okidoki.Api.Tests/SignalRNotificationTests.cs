
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Okidoki.Api.Hubs;
using Okidoki.App.Contracts;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.RealTime;

namespace Okidoki.Api.Tests;

public sealed class SignalRNotificationUnitTests
{
    [Fact]
    public async Task FriendNotificationsRouteToRecipientAndCarryClientPayload()
    {
        var token = TestContext.Current.CancellationToken;
        var hub = new RecordingHubContext();
        var cache = new OnlineCache(new InMemoryUserPresence(), NullLogger<OnlineCache>.Instance);
        var source = new BatchSource();
        var notifier = new SignalRRealTimeNotifier(hub, cache, new GuildAuthorizationService(source, source));
        var friend = new User { Id = 20, Username = "friend", Nickname = "nickname" };
        var createdAt = DateTime.UtcNow;

        await notifier.FriendRequestSentAsync(10, friend, token);
        hub.LastUsers.Should().Equal(10L);
        hub.LastEvent.Should().Be("friend-request");
        hub.LastPayload.Should().BeOfType<UserProfileDto>().Which.Id.Value.Should().Be(friend.Id);

        await notifier.FriendRequestRevokedAsync(10, friend.Id, token);
        hub.LastUsers.Should().Equal(10L);
        hub.LastEvent.Should().Be("friend-request-revoked");
        hub.LastPayload.Should().Be(friend.Id);

        await notifier.FriendAddedAsync(10, friend, createdAt, token);
        hub.LastUsers.Should().Equal(10L);
        hub.LastEvent.Should().Be("friend-added");
        hub.LastPayload.Should().BeEquivalentTo(new FriendDto
        {
            UserId = friend.Id,
            UserName = friend.Username,
            Nickname = friend.Nickname,
            CreatedAt = createdAt,
        });
    }

    [Fact]
    public async Task NotificationsReadAuthorizationOnceAndFailClosedOnErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var cache = new OnlineCache(new InMemoryUserPresence(), NullLogger<OnlineCache>.Instance);
        await cache.InitGuildAsync(new GuildCacheEntry(5, [1, 2, 3], [], [10]));
        var source = new BatchSource();
        var authorization = new GuildAuthorizationService(source, source);
        var hub = new RecordingHubContext();
        var notifier = new SignalRRealTimeNotifier(hub, cache, authorization);
        var message = new ChatMessage { Id = 42, ChannelId = 10, SenderId = 1, Content = "private" };

        await notifier.AddMessageAsync(10, message, token);
        hub.LastUsers.Should().BeEquivalentTo([1L, 2L]);
        source.BatchReads.Should().Be(1);

        source.Fail = true;
        await notifier.Invoking(x => x.EditMessageAsync(10, message, token))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Authorization unavailable");
        hub.EventCount.Should().Be(1);
    }

    private sealed class BatchSource : IGuildAuthorizationDataSource
    {
        public int BatchReads { get; private set; }
        public bool Fail { get; set; }

        public Task<GuildAuthorizationData?> GetAsync(long userId, long guildId, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Per-user authorization was unexpectedly used.");

        public Task<IReadOnlyDictionary<long, GuildAuthorizationData>> GetGuildMembersAsync(
            long guildId, CancellationToken cancellationToken = default)
        {
            BatchReads++;
            if (Fail)
                throw new InvalidOperationException("Authorization unavailable");
            IReadOnlyDictionary<long, GuildAuthorizationData> members = new Dictionary<long, GuildAuthorizationData>
            {
                [1] = new(1, true, GuildPermissions.None),
                [2] = new(1, true, GuildPermissions.ReadContent),
                [3] = new(1, true, GuildPermissions.SendMessages),
            };
            return Task.FromResult(members);
        }
    }
}

[Collection(SqlIntegrationCollection.Name)]
public sealed class SignalRNotificationTests(ApiWebApplicationFactory factory, ITestOutputHelper output)
    : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task HubFilterIsolatesAndRestoresContextAcrossDispatchScopes()
    {
        await using var hubScope = Factory.Services.CreateAsyncScope();
        var services = hubScope.ServiceProvider;
        var accessor = services.GetRequiredService<HubUserContextAccessor>();
        var filter = new UserContextHubFilter(accessor);
        var hub = ActivatorUtilities.CreateInstance<RealTimeHub>(services);
        var hubUserContext = services.GetRequiredService<IUserContext>();
        var method = typeof(RealTimeHub).GetMethod(nameof(RealTimeHub.SendMessage))!;
        var previous = new Okidoki.App.Services.UserContext { UserId = 99 };
        accessor.Current = previous;
        var entered = 0;
        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<object?> Invoke(long userId)
        {
            var context = new HubInvocationContext(
                new TestHubCallerContext(userId, TestContext.Current.CancellationToken),
                services, hub, method, []);
            return await filter.InvokeMethodAsync(context, async _ =>
            {
                if (Interlocked.Increment(ref entered) == 2)
                    bothEntered.SetResult();
                await bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await using var dispatchScope = Factory.Services.CreateAsyncScope();
                var dispatchUserId = dispatchScope.ServiceProvider.GetRequiredService<IUserContext>().UserId;
                hubUserContext.UserId.Should().Be(dispatchUserId);
                return dispatchUserId;
            });
        }

        try
        {
            var results = await Task.WhenAll(Invoke(1), Invoke(2));
            results.Should().Equal(1L, 2L);
            accessor.Current.Should().BeSameAs(previous);

            var context = new HubInvocationContext(
                new TestHubCallerContext(3, TestContext.Current.CancellationToken),
                services, hub, method, []);
            await filter.Invoking(x => x.InvokeMethodAsync(context,
                    _ => ValueTask.FromException<object?>(new InvalidOperationException("test failure"))).AsTask())
                .Should().ThrowAsync<InvalidOperationException>();
            accessor.Current.Should().BeSameAs(previous);
        }
        finally
        {
            accessor.Current = null;
        }
    }

    [Fact]
    public async Task MessageAndTypingNotificationsUseCurrentSqlReadPermission()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("signalr-owner");
        var reader = await RegisterAsync("signalr-reader");
        var denied = await RegisterAsync("signalr-denied");
        var admin = await RegisterAsync("signalr-admin");
        var outsider = await RegisterAsync("signalr-outsider");
        var guild = await owner.Guilds.Create("signalr-guild");
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 3);
        await reader.Guilds.Join(invitation.Code);
        await denied.Guilds.Join(invitation.Code);
        await admin.Guilds.Join(invitation.Code);
        await SetEveryonePermissionsAsync(guild.Id, GuildPermissions.None, token);
        var adminRole = await owner.Guilds.CreateRole(guild.Id, "admin", GuildPermissions.Administrator);
        var sendRole = await owner.Guilds.CreateRole(guild.Id, "send-only", GuildPermissions.SendMessages);
        var readRole = await owner.Guilds.CreateRole(guild.Id, "read-only", GuildPermissions.ReadContent);

        await using var scope = Factory.Services.CreateAsyncScope();
        (await owner.Guilds.AssignRoleStatus(readRole.Id, reader.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await owner.Guilds.AssignRoleStatus(sendRole.Id, denied.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await owner.Guilds.AssignRoleStatus(adminRole.Id, admin.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        cache.AddUserToGuild(guild.Id, outsider.UserId);

        var hub = new RecordingHubContext();
        var notifier = new SignalRRealTimeNotifier(hub, cache, scope.ServiceProvider.GetRequiredService<IGuildAuthorizationService>());
        var channelId = guild.Channels!.First().Id;
        var message = new ChatMessage { Id = 42, ChannelId = channelId, SenderId = owner.UserId, Content = "private" };
        var expected = new[] { owner.UserId, reader.UserId, admin.UserId };

        await notifier.AddMessageAsync(channelId, message, token);
        hub.LastEvent.Should().Be("add");
        hub.LastUsers.Should().BeEquivalentTo(expected);
        await notifier.EditMessageAsync(channelId, message, token);
        hub.LastEvent.Should().Be("edit");
        hub.LastUsers.Should().BeEquivalentTo(expected);
        await notifier.DeleteMessageAsync(channelId, message.Id, token);
        hub.LastEvent.Should().Be("delete");
        hub.LastUsers.Should().BeEquivalentTo(expected);
        await notifier.TypingAsync(channelId, owner.UserId, DateTime.UtcNow, token);
        hub.LastEvent.Should().Be("typing");
        hub.LastUsers.Should().BeEquivalentTo(expected);

        var caller = new TestHubCallerContext(denied.UserId, token);
        var realTimeHub = new RealTimeHub(
            scope.ServiceProvider.GetRequiredService<IUserPresence>(),
            scope.ServiceProvider.GetRequiredService<IUserRepository>(),
            cache, notifier, scope.ServiceProvider.GetRequiredService<IGuildAuthorizationService>(),
            scope.ServiceProvider.GetRequiredService<LiteBus.Commands.Abstractions.ICommandMediator>())
        {
            Context = caller,
        };
        await realTimeHub.Typing(channelId);
        hub.LastEvent.Should().Be("typing");
        hub.LastUsers.Should().BeEquivalentTo(expected);

        caller.UserId = outsider.UserId;
        var sentBeforeDenial = hub.EventCount;
        await realTimeHub.Invoking(x => x.Typing(channelId)).Should().ThrowAsync<HubException>();
        hub.EventCount.Should().Be(sentBeforeDenial);
        caller.UserId = reader.UserId;
        await realTimeHub.Invoking(x => x.Typing(channelId)).Should().ThrowAsync<HubException>();
        hub.EventCount.Should().Be(sentBeforeDenial);
        caller.UserId = denied.UserId;
        (await owner.Guilds.UnassignRoleStatus(sendRole.Id, denied.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        await realTimeHub.Invoking(x => x.Typing(channelId)).Should().ThrowAsync<HubException>();
        await realTimeHub.Invoking(x => x.Typing(-1)).Should().ThrowAsync<HubException>();
        hub.EventCount.Should().Be(sentBeforeDenial);
        caller.UserId = admin.UserId;
        await realTimeHub.Typing(channelId);
        hub.LastEvent.Should().Be("typing");
        caller.UserId = owner.UserId;
        await realTimeHub.Typing(channelId);
        hub.LastEvent.Should().Be("typing");

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        realTimeHub.Context = new TestHubCallerContext(owner.UserId, cancellation.Token);
        var sentBeforeCancellation = hub.EventCount;
        await realTimeHub.Invoking(x => x.Typing(channelId)).Should().ThrowAsync<OperationCanceledException>();
        hub.EventCount.Should().Be(sentBeforeCancellation);

        (await owner.Guilds.UnassignRoleStatus(readRole.Id, reader.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        await notifier.AddMessageAsync(channelId, message, token);
        hub.LastUsers.Should().BeEquivalentTo([owner.UserId, admin.UserId]);
        var sent = hub.EventCount;
        await notifier.Invoking(x => x.EditMessageAsync(channelId + 1, message, token))
            .Should().ThrowAsync<InvalidOperationException>();
        hub.EventCount.Should().Be(sent);
    }
}

internal sealed class TestHubCallerContext(long userId, CancellationToken cancellationToken) : HubCallerContext
{
    public long UserId { get; set; } = userId;
    public override string ConnectionId => "test-connection";
    public override string? UserIdentifier => UserId.ToString();
    public override ClaimsPrincipal? User => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, UserId.ToString())], "test"));
    public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
    public override IFeatureCollection Features { get; } = new FeatureCollection();
    public override CancellationToken ConnectionAborted => cancellationToken;
    public override void Abort() { }
}

internal sealed class RecordingHubContext : IHubContext<RealTimeHub, IRealTimeClient>, IHubClients<IRealTimeClient>, IRealTimeClient
{
    private IReadOnlyList<long> selectedUsers = [];
    public IReadOnlyList<long> LastUsers { get; private set; } = [];
    public string? LastEvent { get; private set; }
    public object? LastPayload { get; private set; }
    public int EventCount { get; private set; }

    public IHubClients<IRealTimeClient> Clients => this;
    public IGroupManager Groups => throw new NotSupportedException();
    public IRealTimeClient All => throw new NotSupportedException();
    public IRealTimeClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
    public IRealTimeClient Client(string connectionId) => throw new NotSupportedException();
    IRealTimeClient IHubClients<IRealTimeClient>.Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
    public IRealTimeClient Group(string groupName) => throw new NotSupportedException();
    public IRealTimeClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
    IRealTimeClient IHubClients<IRealTimeClient>.Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
    public IRealTimeClient User(string userId) => throw new NotSupportedException();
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

    public Task AddMessage(ChatMessageDto message, CancellationToken cancellationToken) => Record("add");
    public Task EditMessage(ChatMessageDto modified) => Record("edit");
    public Task DeleteMessage(long id) => Record("delete");
    public Task Typing(long channelId, long userId, DateTime dateTime) => Record("typing");
    public Task FriendRequest(UserProfileDto userProfile) => Record("friend-request", userProfile);
    public Task FriendRequestRevoked(long senderId) => Record("friend-request-revoked", senderId);
    public Task FriendAdded(FriendDto friend) => Record("friend-added", friend);
    public Task JoinGuild(GuildDto guild) => throw new NotSupportedException();
    public Task LeaveGuild(long guildId) => throw new NotSupportedException();
    public Task AddedChannel(GuildChannelDto channel) => throw new NotSupportedException();
    public Task RemovedChannel(long guildId, long channelId) => throw new NotSupportedException();
    public Task UserOnlineStateChanged(long userId, UserOnlineState state, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task UpdatedProfile(UserProfileDto profile, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task UpdatedGuildProfile(GuildProfileDto profile, CancellationToken cancellationToken) => throw new NotSupportedException();
}
