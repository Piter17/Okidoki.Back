using System.Net;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Threading.Channels;

using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Handlers.Commands.Friend;
using Okidoki.App.Infrastructure.Commands.Friend;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Api.Tests;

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
        var username = cache.Dump().Users[target.UserId].UserName;

        (await sender.FriendsApi.SendRequestByIdAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await sender.FriendsApi.SendRequestByIdAsync(-1, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await sender.FriendsApi.SendRequestByUsernameAsync("not-a-real-user", token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var first = await sender.FriendsApi.SendRequestByUsernameAsync(username, token);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        first.Ok()!.TargetId.Should().Be(target.UserId);
        (await sender.FriendsApi.GetSentRequestsAsyncAsync(token)).Ok()!.Select(x => x.TargetId)
            .Should().Equal(target.UserId);
        (await target.FriendsApi.GetReceivedRequestsAsyncAsync(token)).Ok()!.Select(x => x.SenderId)
            .Should().Equal(sender.UserId);
        (await outsider.FriendsApi.GetReceivedRequestsAsyncAsync(token)).Ok().Should().BeEmpty();

        (await outsider.FriendsApi.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.FriendsApi.DeclineRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.FriendsApi.RevokeRequestAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await sender.FriendsApi.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await target.FriendsApi.DeclineRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await sender.FriendsApi.GetSentRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        (await target.FriendsApi.GetReceivedRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        (await target.FriendsApi.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await sender.FriendsApi.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await sender.FriendsApi.RevokeRequestAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await target.FriendsApi.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await sender.FriendsApi.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await target.FriendsApi.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await target.FriendsApi.AcceptRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await sender.FriendsApi.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var senderFriend = (await sender.FriendsApi.GetFriendsAsync(token)).Ok().Should().ContainSingle().Subject;
        var targetFriend = (await target.FriendsApi.GetFriendsAsync(token)).Ok().Should().ContainSingle().Subject;
        senderFriend.UserId.Should().Be(target.UserId);
        targetFriend.UserId.Should().Be(sender.UserId);
        senderFriend.CreatedAt.Should().Be(targetFriend.CreatedAt);
        cache.GetAllKnownUsers(sender.UserId).Should().Contain(target.UserId);
        cache.GetAllKnownUsers(target.UserId).Should().Contain(sender.UserId);
        (await sender.FriendsApi.GetSentRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        (await target.FriendsApi.GetReceivedRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
    }

    [Fact]
    public async Task ConcurrentReciprocalRequestsCreateOneFriendship()
    {
        var token = TestContext.Current.CancellationToken;
        var first = await RegisterAsync("friend-concurrent-first");
        var second = await RegisterAsync("friend-concurrent-second");
        var results = await Task.WhenAll(
            first.FriendsApi.SendRequestByIdAsync(second.UserId, token),
            second.FriendsApi.SendRequestByIdAsync(first.UserId, token));
        results.Select(result => result.StatusCode).Should().OnlyContain(status => status == HttpStatusCode.OK);

        (await first.FriendsApi.GetFriendsAsync(token)).Ok()!.Select(x => x.UserId).Should().Equal(second.UserId);
        (await second.FriendsApi.GetFriendsAsync(token)).Ok()!.Select(x => x.UserId).Should().Equal(first.UserId);
        (await first.FriendsApi.GetSentRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        (await second.FriendsApi.GetSentRequestsAsyncAsync(token)).Ok().Should().BeEmpty();
        cache.GetAllKnownUsers(first.UserId).Should().Contain(second.UserId);
        cache.GetAllKnownUsers(second.UserId).Should().Contain(first.UserId);

        await using var scope = Factory.Services.CreateAsyncScope();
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

        async Task<SendFriendRequestResult> Send(long actorId, long targetId)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var handler = new FriendCommandHandler(
                scope.ServiceProvider.GetRequiredService<IFriendRepository>(),
                scope.ServiceProvider.GetRequiredService<IUserRepository>(),
                notifier, cache, new UserContext { UserId = actorId });
            return await handler.HandleAsync(new SendFriendRequestByIdCommand(targetId), token);
        }

        (await Send(sender.UserId, target.UserId)).Outcome.Should().Be(SendFriendRequestOutcome.Success);
        (await Send(sender.UserId, target.UserId)).Outcome.Should().Be(SendFriendRequestOutcome.Success);
        calls.Calls.Should().Equal("FriendRequestSentAsync");
        (await target.FriendsApi.DeclineRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Send(sender.UserId, target.UserId)).Outcome.Should().Be(SendFriendRequestOutcome.Success);
        calls.Calls.Should().Equal("FriendRequestSentAsync");
        (await Send(target.UserId, sender.UserId)).Outcome.Should().Be(SendFriendRequestOutcome.Success);
        calls.Calls.Should().Equal("FriendRequestSentAsync");
        (await sender.FriendsApi.GetFriendsAsync(token)).Ok()!.Select(x => x.UserId).Should().Equal(target.UserId);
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
            .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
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

        (await sender.FriendsApi.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        var first = await notifications.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
        first.Id.Should().Be(sender.UserId);

        (await sender.FriendsApi.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await target.FriendsApi.DeclineRequestAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await sender.FriendsApi.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await target.FriendsApi.SendRequestByIdAsync(sender.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);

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

        (await marker.FriendsApi.SendRequestByIdAsync(target.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);

        var next = await notifications.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
        next.Id.Should().Be(marker.UserId);
        notifications.Reader.TryRead(out _).Should().BeFalse();
    }
}
