using System.Net;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading.Channels;

using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.Api.Configuration;
using Okidoki.Api.Tests.Tests.Unit.Guilds;
using LiteBus.Events.Abstractions;
using Okidoki.App.Handlers.Events.Friend;
using Okidoki.App.Infrastructure.Commands.Friend;
using Okidoki.App.Infrastructure.Events;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Api.Tests.Tests.Integration.Friends;

[Collection(SqlIntegrationCollection.Name)]
public sealed class FriendIntegrationTests(ApiWebApplicationFactory factory, ITestOutputHelper output)
    : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task RequestsPersistAndOnlyParticipantsCanChangePendingRequests()
    {
        var token = TestContext.Current.CancellationToken;
        var sender = await RegisterAsync("friend-sender");
        var target = await RegisterAsync("friend-target");
        var outsider = await RegisterAsync("friend-outsider");
        await using var setupScope = Factory.Services.CreateAsyncScope();
        var username = (await setupScope.ServiceProvider.GetRequiredService<IUserRepository>()
            .GetUserAsync(target.UserId, token))!.Username;

        (await sender.Friends.SendRequestByIdAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await sender.Friends.SendRequestByIdAsync(-1, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await sender.Friends.SendRequestByUsernameAsync("not-a-real-user", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var first = await sender.Friends.SendRequestByUsernameAsync(username, token);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        first.Ok()!.TargetId.Should().Be(target.UserId);
        (await sender.Friends.GetSentRequestsAsyncAsync(token)).Ok()!.Select(x => x.TargetId)
            .Should().Equal(target.UserId);
        (await target.Friends.GetReceivedRequestsAsyncAsync(token)).Ok()!.Select(x => x.SenderId)
            .Should().Equal(sender.UserId);
        (await outsider.Friends.GetReceivedRequestsAsyncAsync(token)).Ok().Should().BeEmpty();

        (await outsider.Friends.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.Friends.DeclineRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.Friends.RevokeRequestAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await sender.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await target.Friends.DeclineRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await sender.Friends.GetSentRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        (await target.Friends.GetReceivedRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        (await target.Friends.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await sender.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await sender.Friends.RevokeRequestAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await target.Friends.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await sender.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await target.Friends.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await target.Friends.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await sender.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var senderFriend = (await sender.Friends.GetFriendsAsync(token)).Ok().Should().ContainSingle().Subject;
        var targetFriend = (await target.Friends.GetFriendsAsync(token)).Ok().Should().ContainSingle().Subject;
        senderFriend.UserId.Should().Be(target.UserId);
        targetFriend.UserId.Should().Be(sender.UserId);
        senderFriend.CreatedAt.Should().Be(targetFriend.CreatedAt);
        var recipients = setupScope.ServiceProvider.GetRequiredService<IRealTimeRecipientSource>();
        (await recipients.GetKnownUserIdsAsync(sender.UserId, token)).Should().Contain(target.UserId);
        (await recipients.GetKnownUserIdsAsync(target.UserId, token)).Should().Contain(sender.UserId);
        (await sender.Friends.GetSentRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        (await target.Friends.GetReceivedRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
    }

    [Fact]
    public async Task ConcurrentReciprocalRequestsCreateOneFriendship()
    {
        var token = TestContext.Current.CancellationToken;
        var first = await RegisterAsync("friend-concurrent-first");
        var second = await RegisterAsync("friend-concurrent-second");
        var results = await Task.WhenAll(
            first.Friends.SendRequestByIdAsync(second.UserId, token),
            second.Friends.SendRequestByIdAsync(first.UserId, token));
        results.Select(result => result.StatusCode).Should().OnlyContain(status => status == HttpStatusCode.OK);

        (await first.Friends.GetFriendsAsync(token)).Ok()!.Select(x => x.UserId).Should().Equal(second.UserId);
        (await second.Friends.GetFriendsAsync(token)).Ok()!.Select(x => x.UserId).Should().Equal(first.UserId);
        (await first.Friends.GetSentRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        (await second.Friends.GetSentRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        await using var scope = Factory.Services.CreateAsyncScope();
        var recipients = scope.ServiceProvider.GetRequiredService<IRealTimeRecipientSource>();
        (await recipients.GetKnownUserIdsAsync(first.UserId, token)).Should().Contain(second.UserId);
        (await recipients.GetKnownUserIdsAsync(second.UserId, token)).Should().Contain(first.UserId);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.FriendRelations.CountAsync(
            x => x.UserAId == Math.Min(first.UserId, second.UserId) && x.UserBId == Math.Max(first.UserId, second.UserId), token))
            .Should().Be(1);
        (await db.FriendRequests.CountAsync(
            x => (x.SenderId == first.UserId && x.TargetId == second.UserId)
              || (x.SenderId == second.UserId && x.TargetId == first.UserId), token))
            .Should().Be(2);
    }

    [Fact]
    public async Task RepeatedAndReopenedRequestsDoNotSendAnotherNotification()
    {
        var token = TestContext.Current.CancellationToken;
        var sender = await RegisterAsync("friend-notify-sender");
        var target = await RegisterAsync("friend-notify-target");
        var notifier = DispatchProxy.Create<IRealTimeNotifier, GuildCommandPipelineTests.NotifierProxy>();
        var calls = (GuildCommandPipelineTests.NotifierProxy)notifier;

        var events = DispatchProxy.Create<IEventMediator, FriendEventMediatorProxy>();
        ((FriendEventMediatorProxy)events).Handler = new FriendEventHandler(notifier);

        async Task<FriendRequestSendResult> Send(long actorId, long targetId)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            var service = new FriendRequestService(
                scope.ServiceProvider.GetRequiredService<IFriendRepository>(),
                users, scope.ServiceProvider.GetRequiredService<IFriendPairTransaction>(), events);
            var recipient = await users.GetUserAsync(targetId, token)
                ?? throw new InvalidOperationException("The test recipient does not exist.");
            return await service.SendAsync(new FriendPair(actorId, targetId), actorId, recipient, token);
        }

        (await Send(sender.UserId, target.UserId)).Status.Should().Be(FriendRequestSendStatus.Created);
        (await Send(sender.UserId, target.UserId)).Status.Should().Be(FriendRequestSendStatus.AlreadyPending);
        calls.Calls.Should().Equal("FriendRequestSentAsync");
        (await target.Friends.DeclineRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Send(sender.UserId, target.UserId)).Status.Should().Be(FriendRequestSendStatus.Reopened);
        calls.Calls.Should().Equal("FriendRequestSentAsync");
        (await Send(target.UserId, sender.UserId)).Status.Should().Be(FriendRequestSendStatus.Accepted);
        calls.Calls.Should().Equal("FriendRequestSentAsync", "FriendAddedAsync", "FriendAddedAsync");
        (await sender.Friends.GetFriendsAsync(token)).Ok()!.Select(x => x.UserId).Should().Equal(target.UserId);
    }

    [Fact]
    public async Task SignalRDeliversOnlyTheFirstRequestAndNotAReciprocalAcceptance()
    {
        var token = TestContext.Current.CancellationToken;
        var sender = await RegisterAsync("friend-hub-sender");
        var target = await RegisterAsync("friend-hub-target");
        var marker = await RegisterAsync("friend-hub-marker");
        var notifications = Channel.CreateUnbounded<Okidoki.App.Contracts.UserProfileDto>();
        var onlineStates = Channel.CreateUnbounded<(long UserId, Okidoki.App.Contracts.UserOnlineState State)>();

        await using var hub = new HubConnectionBuilder()
            .AddJsonProtocol(options =>
            {
                options.PayloadSerializerOptions.Converters.Add(
                    new SnowflakeIdJsonConverter(SnowflakeMode.Long));
                options.PayloadSerializerOptions.Converters.Add(
                    new JsonStringEnumConverter());
            })
            .WithUrl(new Uri(Factory.Server.BaseAddress, "/hubs/realtime"), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => Factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(target.AccessToken);
            })
            .Build();
        using var subscription = hub.On<Okidoki.App.Contracts.UserProfileDto>(
            "FriendRequest", profile => notifications.Writer.TryWrite(profile));
        using var presenceSubscription = hub.On<long, Okidoki.App.Contracts.UserOnlineState>(
            "UserOnlineStateChanged", (userId, state) => onlineStates.Writer.TryWrite((userId, state)));
        await hub.StartAsync(token);
        var targetOnline = await onlineStates.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
        targetOnline.Should().Be((target.UserId, Okidoki.App.Contracts.UserOnlineState.Online));

        (await sender.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        var first = await notifications.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
        first.Id.Value.Should().Be(sender.UserId);

        (await sender.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await target.Friends.DeclineRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await sender.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await target.Friends.SendRequestByIdAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);

        await using var senderHub = new HubConnectionBuilder()
            .WithUrl(new Uri(Factory.Server.BaseAddress, "/hubs/realtime"), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => Factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(sender.AccessToken);
            })
            .Build();
        await senderHub.StartAsync(token);
        var online = await onlineStates.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
        online.Should().Be((sender.UserId, Okidoki.App.Contracts.UserOnlineState.Online));

        (await marker.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);

        var next = await notifications.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
        next.Id.Value.Should().Be(marker.UserId);
        notifications.Reader.TryRead(out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SignalRDeliversRevocationAndNewFriendshipToParticipants(bool reciprocal)
    {
        var token = TestContext.Current.CancellationToken;
        var sender = await RegisterAsync("friend-events-sender");
        var target = await RegisterAsync("friend-events-target");
        var outsider = await RegisterAsync("friend-events-outsider");
        var received = Channel.CreateUnbounded<Okidoki.App.Contracts.UserProfileDto>();
        var revoked = Channel.CreateUnbounded<long>();
        var senderFriends = Channel.CreateUnbounded<Okidoki.App.Contracts.FriendDto>();
        var targetFriends = Channel.CreateUnbounded<Okidoki.App.Contracts.FriendDto>();
        var outsiderEvents = Channel.CreateUnbounded<string>();

        HubConnection Connection(string accessToken)
            => new HubConnectionBuilder()
                .AddJsonProtocol(options =>
                {
                    options.PayloadSerializerOptions.Converters.Add(new SnowflakeIdJsonConverter(SnowflakeMode.Long));
                    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
                })
                .WithUrl(new Uri(Factory.Server.BaseAddress, "/hubs/realtime"), options =>
                {
                    options.Transports = HttpTransportType.LongPolling;
                    options.HttpMessageHandlerFactory = _ => Factory.Server.CreateHandler();
                    options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
                })
                .Build();

        await using var senderHub = Connection(sender.AccessToken);
        await using var targetHub = Connection(target.AccessToken);
        await using var outsiderHub = Connection(outsider.AccessToken);
        using var requestSubscription = targetHub.On<Okidoki.App.Contracts.UserProfileDto>(
            "FriendRequest", request => received.Writer.TryWrite(request));
        using var revokeSubscription = targetHub.On<long>(
            "FriendRequestRevoked", senderId => revoked.Writer.TryWrite(senderId));
        using var senderSubscription = senderHub.On<Okidoki.App.Contracts.FriendDto>(
            "FriendAdded", friend => senderFriends.Writer.TryWrite(friend));
        using var targetSubscription = targetHub.On<Okidoki.App.Contracts.FriendDto>(
            "FriendAdded", friend => targetFriends.Writer.TryWrite(friend));
        using var outsiderFriendSubscription = outsiderHub.On<Okidoki.App.Contracts.FriendDto>(
            "FriendAdded", _ => outsiderEvents.Writer.TryWrite("friend"));
        using var outsiderRevokeSubscription = outsiderHub.On<long>(
            "FriendRequestRevoked", _ => outsiderEvents.Writer.TryWrite("revoked"));
        using var outsiderRequestSubscription = outsiderHub.On<Okidoki.App.Contracts.UserProfileDto>(
            "FriendRequest", _ => outsiderEvents.Writer.TryWrite("request"));
        await Task.WhenAll(senderHub.StartAsync(token), targetHub.StartAsync(token), outsiderHub.StartAsync(token));

        (await sender.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await received.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token))
            .Id.Value.Should().Be(sender.UserId);
        (await sender.Friends.RevokeRequestAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await revoked.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token))
            .Should().Be(sender.UserId);
        (await sender.Friends.RevokeRequestAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await sender.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);

        if (reciprocal)
            (await target.Friends.SendRequestByIdAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        else
            (await target.Friends.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var senderFriend = await senderFriends.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
        var targetFriend = await targetFriends.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
        senderFriend.UserId.Value.Should().Be(target.UserId);
        targetFriend.UserId.Value.Should().Be(sender.UserId);
        await using var profileScope = Factory.Services.CreateAsyncScope();
        var userRepository = profileScope.ServiceProvider.GetRequiredService<IUserRepository>();
        (await userRepository.GetUserAsync(target.UserId, token))!.Username.Should().Be(senderFriend.UserName);
        (await userRepository.GetUserAsync(sender.UserId, token))!.Username.Should().Be(targetFriend.UserName);
        senderFriend.CreatedAt.Should().Be(targetFriend.CreatedAt);
        var persisted = (await sender.Friends.GetFriendsAsync(token)).Ok()!.Single();
        senderFriend.CreatedAt.Should().Be(persisted.CreatedAt);
        (await target.Friends.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // A subsequent message on the same connection is a delivery barrier.
        (await outsider.Friends.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await received.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token))
            .Id.Value.Should().Be(outsider.UserId);
        revoked.Reader.TryRead(out _).Should().BeFalse();
        targetFriends.Reader.TryRead(out _).Should().BeFalse();
        received.Reader.TryRead(out _).Should().BeFalse();
        outsiderEvents.Reader.TryRead(out _).Should().BeFalse();
    }

    [Fact]
    public async Task FailedTransactionDoesNotPersistRequestOrPublishNotification()
    {
        var token = TestContext.Current.CancellationToken;
        var sender = await RegisterAsync("friend-fail-sender");
        var target = await RegisterAsync("friend-fail-target");
        var notifier = DispatchProxy.Create<IRealTimeNotifier, GuildCommandPipelineTests.NotifierProxy>();
        var events = DispatchProxy.Create<IEventMediator, FriendEventMediatorProxy>();
        ((FriendEventMediatorProxy)events).Handler = new FriendEventHandler(notifier);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            var recipient = await users.GetUserAsync(target.UserId, token)
                ?? throw new InvalidOperationException("The test recipient does not exist.");
            var service = new FriendRequestService(
                scope.ServiceProvider.GetRequiredService<IFriendRepository>(), users,
                new FailingFriendPairTransaction(scope.ServiceProvider.GetRequiredService<IFriendPairTransaction>()), events);
            await service.Invoking(x => x.SendAsync(new FriendPair(sender.UserId, target.UserId), sender.UserId, recipient, token))
                .Should().ThrowAsync<InvalidOperationException>().WithMessage("Transaction failed.");
        }

        ((GuildCommandPipelineTests.NotifierProxy)notifier).Calls.Should().BeEmpty();
        (await sender.Friends.GetSentRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
    }

    public class FriendEventMediatorProxy : DispatchProxy
    {
        public FriendEventHandler Handler { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var token = args?.OfType<CancellationToken>().SingleOrDefault() ?? default;
            return args?[0] switch
            {
                FriendRequestCreatedEvent message => Handler.HandleAsync(message, token),
                FriendRequestRevokedEvent message => Handler.HandleAsync(message, token),
                FriendshipCreatedEvent message => Handler.HandleAsync(message, token),
                _ => throw new InvalidOperationException($"Unexpected event call: {targetMethod?.Name}."),
            };
        }
    }

    private sealed class FailingFriendPairTransaction(IFriendPairTransaction inner) : IFriendPairTransaction
    {
        public Task<TResult> ExecuteAsync<TResult>(
            FriendPair pair, Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken = default)
            => inner.ExecuteAsync<TResult>(pair, async ct =>
            {
                await operation(ct);
                throw new InvalidOperationException("Transaction failed.");
            }, cancellationToken);
    }
}
