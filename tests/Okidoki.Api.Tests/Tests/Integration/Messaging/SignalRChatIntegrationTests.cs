using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Serialization;
using System.Threading.Channels;

using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.Api.Configuration;
using Okidoki.Api.Hubs;
using Okidoki.Api.Json;
using Okidoki.App.Contracts;
using Okidoki.App.Handlers.Commands.Guild;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.Domain.Authorization;

namespace Okidoki.Api.Tests.Tests.Integration.Messaging;

[Collection(SqlIntegrationCollection.Name)]
public sealed class SignalRChatIntegrationTests(ApiWebApplicationFactory factory, ITestOutputHelper output)
    : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task HubSendMessageUsesCallerIdentityAndChannelPermissions()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("hub-send-owner");
        var writer = await RegisterAsync("hub-send-writer");
        var reader = await RegisterAsync("hub-send-reader");
        var outsider = await RegisterAsync("hub-send-outsider");
        var guild = await owner.Guilds.Create("hub-send-guild");
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 2);
        await writer.Guilds.Join(invitation.Code);
        await reader.Guilds.Join(invitation.Code);
        await SetEveryonePermissionsAsync(guild.Id, GuildPermissions.ReadContent, token);
        var sendRole = await owner.Guilds.CreateRole(guild.Id, "hub-writer", GuildPermissions.SendMessages);
        (await owner.Guilds.AssignRoleStatus(sendRole.Id, writer.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        var channelId = guild.MainChannelId!.Value;

        var connections = new List<Observer>();
        try
        {
            foreach (var user in new[] { owner, writer, reader, outsider })
            {
                var observer = new Observer(Factory, user);
                connections.Add(observer);
                await observer.StartAsync(token);
            }
            await AssertEventsAsync(connections, NewExpected(4), token);

            var ownerSend = connections[0].Hub.InvokeAsync<ChatMessageDto>(
                "SendMessage", channelId, "owner message", token);
            var writerSend = connections[1].Hub.InvokeAsync<ChatMessageDto>(
                "SendMessage", channelId, "writer message", token);
            var messages = await Task.WhenAll(ownerSend, writerSend);
            messages[0].SenderId.Value.Should().Be(owner.UserId);
            messages[1].SenderId.Value.Should().Be(writer.UserId);
            messages.Should().OnlyContain(message => message.GuildChannelId.Value == channelId);

            await connections[2].Hub.Invoking(hub => hub.InvokeAsync<ChatMessageDto>(
                    "SendMessage", channelId, "reader denied", token))
                .Should().ThrowAsync<HubException>();
            await connections[3].Hub.Invoking(hub => hub.InvokeAsync<ChatMessageDto>(
                    "SendMessage", channelId, "outsider denied", token))
                .Should().ThrowAsync<HubException>();
            await connections[0].Hub.Invoking(hub => hub.InvokeAsync<ChatMessageDto>(
                    "SendMessage", channelId, (string?)null, token))
                .Should().ThrowAsync<HubException>();

            var expectedSignals = new[]
            {
                new Signal("add", messages[0].Id, channelId, owner.UserId, "owner message"),
                new Signal("add", messages[1].Id, channelId, writer.UserId, "writer message"),
            };
            var marker = Guid.NewGuid().ToString();
            var hubContext = Factory.Services.GetRequiredService<IHubContext<RealTimeHub>>();
            await hubContext.Clients.Users(connections.Select(x => x.UserId.ToString()).ToArray())
                .SendAsync("TestBarrier", marker, token);
            foreach (var connection in connections)
                await connection.WaitForMarkerAsync(marker, token);
            foreach (var connection in connections.Take(3))
                connection.Drain().Should().BeEquivalentTo(expectedSignals);
            connections[3].Drain().Should().BeEmpty();

            var saved = await owner.Channels.GetMessages(channelId, token);
            saved.Select(message => message.Id).Should().BeEquivalentTo(
                messages.Select(message => message.Id.Value));
        }
        finally
        {
            foreach (var connection in connections)
                await connection.DisposeAsync();
        }
    }

    [Fact]
    public async Task ChatEventsReachOnlyAuthorizedConnectionsAcrossGuildsAndPermissionChanges()
    {
        var token = TestContext.Current.CancellationToken;
        var users = new UserClient[8];
        var connections = new List<Observer>();
        try
        {
            for (var i = 0; i < users.Length; i++)
            {
                users[i] = await RegisterAsync($"signalr-chat-{i}");
                var observer = new Observer(Factory, users[i]);
                connections.Add(observer);
                await observer.StartAsync(token);
            }

            int[][] memberships =
            [
                [0, 1, 3, 4, 5],
                [1, 2, 4, 5, 6],
                [2, 0, 3, 6, 7],
            ];
            var guilds = new List<TestGuild>();
            var expected = NewExpected();
            foreach (var (memberIndexes, index) in memberships.Select((members, index) => (members, index)))
            {
                var members = memberIndexes.Select(i => users[i]).ToArray();
                var owner = members[0];
                var guild = await owner.Guilds.Create($"signalr-chat-guild-{index}");
                expected[memberIndexes[0]].Add(new("join", guild.Id));
                var invitation = await owner.Guilds.CreateInvitation(guild.Id, 4);
                for (var i = 1; i < members.Length; i++)
                {
                    await members[i].Guilds.Join(invitation.Code);
                    expected[memberIndexes[i]].Add(new("join", guild.Id));
                }

                await SetEveryonePermissionsAsync(guild.Id, GuildPermissions.None, token);
                var readRole = await owner.Guilds.CreateRole(guild.Id, "read-only", GuildPermissions.ReadContent);
                var sendRole = await owner.Guilds.CreateRole(guild.Id, "send-only", GuildPermissions.SendMessages);
                var writerRole = await owner.Guilds.CreateRole(guild.Id, "writer", GuildPermissions.ReadContent | GuildPermissions.SendMessages);
                (await owner.Guilds.AssignRoleStatus(writerRole.Id, members[1].UserId, token)).Should().Be(HttpStatusCode.NoContent);
                (await owner.Guilds.AssignRoleStatus(writerRole.Id, members[4].UserId, token)).Should().Be(HttpStatusCode.NoContent);
                (await owner.Guilds.AssignRoleStatus(readRole.Id, members[2].UserId, token)).Should().Be(HttpStatusCode.NoContent);
                (await owner.Guilds.AssignRoleStatus(sendRole.Id, members[3].UserId, token)).Should().Be(HttpStatusCode.NoContent);
                guilds.Add(new(guild.Id, guild.MainChannelId!.Value, memberIndexes, writerRole.Id, readRole.Id));
            }
            await AssertEventsAsync(connections, expected, token);

            expected = NewExpected();
            foreach (var guild in guilds)
            {
                var name = $"updated-{guild.Id}";
                (await users[guild.Members[2]].Guilds.UpdateGuildNameStatus(guild.Id, "denied", token))
                    .Should().Be(HttpStatusCode.NotFound);
                var outsider = Enumerable.Range(0, users.Length).First(i => !guild.Members.Contains(i));
                (await users[outsider].Guilds.UpdateGuildNameStatus(guild.Id, "denied", token))
                    .Should().Be(HttpStatusCode.NotFound);
                (await users[guild.Members[0]].Guilds.UpdateGuildNameStatus(guild.Id, $"  {name}  ", token))
                    .Should().Be(HttpStatusCode.OK);
                (await users[guild.Members[0]].Guilds.Get(guild.Id)).Name.Should().Be(name);
                AddExpected(expected, guild.Members, new("guild-profile", guild.Id, guild.ChannelId, Content: name));
            }
            await AssertEventsAsync(connections, expected, token);

            expected = NewExpected();
            var imageGuild = guilds[0];
            const string imageUrl = "https://example.test/guild/image.png";
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var handler = new UpdateGuildProfileHandler(
                    scope.ServiceProvider.GetRequiredService<IGuildRepository>(),
                    new TestImageStorage(),
                    scope.ServiceProvider.GetRequiredService<IRealTimeNotifier>());
                using var image = new MemoryStream([1, 2, 3]);
                var profile = await handler.HandleAsync(
                    new UpdateGuildImageCommand(imageGuild.Id, image, "image.png", "image/png"), token);
                profile!.Image.Should().Be(imageUrl);
                await scope.ServiceProvider.GetRequiredService<LiteBus.Messaging.Abstractions.IUnitOfWork>().CommitAsync(token);
                await handler.HandleCompletionAsync(
                    new LiteBus.Messaging.Abstractions.MessageCompletionContext
                    {
                        Message = new UpdateGuildImageCommand(imageGuild.Id, image, "image.png", "image/png"),
                        Outcome = LiteBus.Messaging.Abstractions.MediationOutcome.Succeeded,
                        MessageResult = profile,
                    }.AsTyped<UpdateGuildImageCommand, Okidoki.App.Contracts.GuildProfileDto?>(),
                    token);
            }
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var storedProfile = await scope.ServiceProvider.GetRequiredService<IGuildRepository>()
                    .GetProfileAsync(imageGuild.Id, token);
                storedProfile!.Image.Should().Be(imageUrl);
            }
            var returnedImage = new Uri((await users[imageGuild.Members[0]].Guilds.Get(imageGuild.Id)).Image!);
            returnedImage.AbsolutePath.Should().Be("/devstoreaccount1/guild/image.png");
            returnedImage.Query.Should().Contain("sig=");
            AddExpected(expected, imageGuild.Members,
                new("guild-profile", imageGuild.Id, imageGuild.ChannelId, Content: $"updated-{imageGuild.Id}",
                    Image: "/devstoreaccount1/guild/image.png", SignedImage: true));
            await AssertEventsAsync(connections, expected, token);

            expected = NewExpected();
            foreach (var guild in guilds)
            {
                var owner = users[guild.Members[0]];
                var channel = await owner.Guilds.CreateChannel(guild.Id, $"extra-{guild.Id}", token);
                AddExpected(expected, guild.Members, new("channel-add", channel.Id, guild.Id, Content: channel.Name));
                (await owner.Guilds.RemoveChannel(guild.Id, channel.Id, token)).Should().Be(HttpStatusCode.NoContent);
                AddExpected(expected, guild.Members, new("channel-remove", channel.Id, guild.Id));
            }
            await AssertEventsAsync(connections, expected, token);

            expected = NewExpected();
            var messages = new List<(TestGuild Guild, long WriterMessageId, long SendOnlyMessageId)>();
            foreach (var guild in guilds)
            {
                var writer = users[guild.Members[1]];
                var sendOnly = users[guild.Members[3]];
                var writerText = $"writer-{guild.Id}";
                var sendOnlyText = $"send-only-{guild.Id}";
                var (writerStatus, writerMessage) = await writer.Channels.SendMessage(guild.ChannelId, writerText, token);
                writerStatus.Should().Be(HttpStatusCode.OK);
                writerMessage.Should().NotBeNull();
                var (sendStatus, sendMessage) = await sendOnly.Channels.SendMessage(guild.ChannelId, sendOnlyText, token);
                sendStatus.Should().Be(HttpStatusCode.OK);
                sendMessage.Should().NotBeNull();
                var readers = guild.Readers();
                AddExpected(expected, readers, new("add", writerMessage.Id, guild.ChannelId, writer.UserId, writerText));
                AddExpected(expected, readers, new("add", sendMessage.Id, guild.ChannelId, sendOnly.UserId, sendOnlyText));
                messages.Add((guild, writerMessage.Id, sendMessage.Id));
            }
            await AssertEventsAsync(connections, expected, token);

            expected = NewExpected();
            foreach (var (guild, writerMessageId, sendOnlyMessageId) in messages)
            {
                var writer = users[guild.Members[1]];
                var sendOnly = users[guild.Members[3]];
                var reader = users[guild.Members[2]];
                (await reader.Channels.EditMessage(guild.ChannelId, writerMessageId, token)).Should().Be(HttpStatusCode.NotFound);
                (await writer.Channels.DeleteMessage(guild.ChannelId, sendOnlyMessageId, token)).Should().Be(HttpStatusCode.NotFound);
                (await writer.Channels.EditMessage(guild.ChannelId, writerMessageId, token)).Should().Be(HttpStatusCode.OK);
                (await sendOnly.Channels.DeleteMessage(guild.ChannelId, sendOnlyMessageId, token)).Should().Be(HttpStatusCode.NoContent);
                AddExpected(expected, guild.Readers(), new("edit", writerMessageId, guild.ChannelId, writer.UserId, "edited"));
                AddExpected(expected, guild.Readers(), new("delete", sendOnlyMessageId));

                await connections[guild.Members[3]].Hub.InvokeAsync("Typing", guild.ChannelId, token);
                await connections[guild.Members[2]].Hub.Invoking(hub => hub.InvokeAsync("Typing", guild.ChannelId, token))
                    .Should().ThrowAsync<HubException>();
                var outsider = Enumerable.Range(0, users.Length).First(i => !guild.Members.Contains(i));
                await connections[outsider].Hub.Invoking(hub => hub.InvokeAsync("Typing", guild.ChannelId, token))
                    .Should().ThrowAsync<HubException>();
                AddExpected(expected, guild.Readers(), new("typing", guild.ChannelId, SenderId: sendOnly.UserId));
            }
            await AssertEventsAsync(connections, expected, token);

            expected = NewExpected();
            foreach (var guild in guilds)
            {
                var owner = users[guild.Members[0]];
                var writer = users[guild.Members[1]];
                var reader = users[guild.Members[2]];
                (await owner.Guilds.UnassignRoleStatus(guild.WriterRoleId, writer.UserId, token)).Should().Be(HttpStatusCode.NoContent);
                (await owner.Guilds.UnassignRoleStatus(guild.ReadRoleId, reader.UserId, token)).Should().Be(HttpStatusCode.NoContent);
                (await writer.Channels.SendMessage(guild.ChannelId, "denied", token)).Status.Should().Be(HttpStatusCode.NotFound);
                var text = $"revoked-{guild.Id}";
                var (status, message) = await owner.Channels.SendMessage(guild.ChannelId, text, token);
                status.Should().Be(HttpStatusCode.OK);
                message.Should().NotBeNull();
                AddExpected(expected, [guild.Members[0], guild.Members[4]],
                    new("add", message.Id, guild.ChannelId, owner.UserId, text));
            }
            await AssertEventsAsync(connections, expected, token);

            expected = NewExpected();
            foreach (var guild in guilds)
            {
                var owner = users[guild.Members[0]];
                var reader = users[guild.Members[2]];
                var removed = users[guild.Members[4]];
                (await owner.Guilds.AssignRoleStatus(guild.ReadRoleId, reader.UserId, token)).Should().Be(HttpStatusCode.NoContent);
                (await owner.Guilds.KickUserStatus(guild.Id, removed.UserId, token)).Should().Be(HttpStatusCode.NoContent);
                expected[guild.Members[4]].Add(new("leave", guild.Id));
                var text = $"restored-{guild.Id}";
                var (status, message) = await owner.Channels.SendMessage(guild.ChannelId, text, token);
                status.Should().Be(HttpStatusCode.OK);
                message.Should().NotBeNull();
                AddExpected(expected, [guild.Members[0], guild.Members[2]],
                    new("add", message.Id, guild.ChannelId, owner.UserId, text));
            }
            await AssertEventsAsync(connections, expected, token);
        }
        finally
        {
            foreach (var connection in connections)
                await connection.DisposeAsync();
        }
    }

    [Fact]
    public async Task MultipleConnectionsReceiveChatAndPresenceRemainsOnlineUntilTheLastDisconnect()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("signalr-multi-owner");
        var reader = await RegisterAsync("signalr-multi-reader");
        var guild = await owner.Guilds.Create("signalr-multi-guild");
        var invitation = await owner.Guilds.CreateInvitation(guild.Id, 1);
        await reader.Guilds.Join(invitation.Code);
        var channelId = guild.Channels!.First().Id;
        var connections = new List<Observer>();
        try
        {
            var first = new Observer(Factory, owner);
            connections.Add(first);
            await first.StartAsync(token);
            var other = new Observer(Factory, reader);
            connections.Add(other);
            await other.StartAsync(token);
            await AssertEventsAsync(connections, NewExpected(2), token);
            first.DrainPresence();
            other.DrainPresence();

            var second = new Observer(Factory, owner);
            connections.Add(second);
            await second.StartAsync(token, expectOnline: false);
            await second.Hub.InvokeAsync("Typing", channelId, token);
            var expected = NewExpected(3);
            AddExpected(expected, [0, 1, 2], new("typing", channelId, SenderId: owner.UserId));
            await AssertEventsAsync(connections, expected, token);
            var presence = Factory.Services.GetRequiredService<IUserPresence>();
            (await presence.IsOnlineAsync(owner.UserId, token)).Should().BeTrue();
            first.DrainPresence().Should().BeEmpty();
            other.DrainPresence().Should().BeEmpty();

            await second.DisposeAsync();
            connections.Remove(second);
            (await presence.IsOnlineAsync(owner.UserId, token)).Should().BeTrue();
            await AssertEventsAsync(connections, NewExpected(2), token);
            other.DrainPresence().Should().BeEmpty();

            var (status, message) = await owner.Channels.SendMessage(channelId, "still online", token);
            status.Should().Be(HttpStatusCode.OK);
            message.Should().NotBeNull();
            expected = NewExpected(2);
            AddExpected(expected, [0, 1], new("add", message.Id, channelId, owner.UserId, "still online"));
            await AssertEventsAsync(connections, expected, token);

            await first.DisposeAsync();
            connections.Remove(first);
            await other.WaitForPresenceAsync(owner.UserId, UserOnlineState.Offline, token);
            await WaitForOfflineAsync(presence, owner.UserId, token);
        }
        finally
        {
            foreach (var connection in connections)
                await connection.DisposeAsync();
        }
    }

    [Fact]
    public async Task PresenceChangesReachFriendsAndGuildMembersButNotOutsiders()
    {
        var token = TestContext.Current.CancellationToken;
        var subject = await RegisterAsync("signalr-presence-subject");
        var guildmate = await RegisterAsync("signalr-presence-guildmate");
        var friend = await RegisterAsync("signalr-presence-friend");
        var outsider = await RegisterAsync("signalr-presence-outsider");
        var guild = await subject.Guilds.Create("signalr-presence-guild");
        var invitation = await subject.Guilds.CreateInvitation(guild.Id, 1);
        await guildmate.Guilds.Join(invitation.Code);
        (await subject.Friends.SendRequestByIdAsync(friend.UserId, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await friend.Friends.AcceptRequestAsync(subject.UserId, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var connections = new List<Observer>();
        try
        {
            foreach (var user in new[] { subject, guildmate, friend, outsider })
            {
                var connection = new Observer(Factory, user);
                connections.Add(connection);
                await connection.StartAsync(token);
            }
            await AssertEventsAsync(connections, NewExpected(4), token);
            foreach (var connection in connections)
                connection.DrainPresence();

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>()
                    .GetUserAsync(subject.UserId, token);
                user.Should().NotBeNull();
                await scope.ServiceProvider.GetRequiredService<IRealTimeNotifier>()
                    .UserProfileChangedAsync(user, token);
                var expected = NewExpected(4);
                AddExpected(expected, [0, 1, 2], new("user-profile", subject.UserId, Content: user.Username));
                await AssertEventsAsync(connections, expected, token);
            }

            var subjectConnection = connections[0];
            await subjectConnection.DisposeAsync();
            connections.Remove(subjectConnection);
            await connections[0].WaitForPresenceAsync(subject.UserId, UserOnlineState.Offline, token);
            await connections[1].WaitForPresenceAsync(subject.UserId, UserOnlineState.Offline, token);
            await AssertEventsAsync(connections, NewExpected(3), token);
            connections[0].DrainPresence().Should().Equal((subject.UserId, UserOnlineState.Offline));
            connections[1].DrainPresence().Should().Equal((subject.UserId, UserOnlineState.Offline));
            connections[2].DrainPresence().Should().BeEmpty();

            var reconnected = new Observer(Factory, subject);
            connections.Add(reconnected);
            await reconnected.StartAsync(token);
            await connections[0].WaitForPresenceAsync(subject.UserId, UserOnlineState.Online, token);
            await connections[1].WaitForPresenceAsync(subject.UserId, UserOnlineState.Online, token);
            await AssertEventsAsync(connections, NewExpected(4), token);
            connections[0].DrainPresence().Should().Equal((subject.UserId, UserOnlineState.Online));
            connections[1].DrainPresence().Should().Equal((subject.UserId, UserOnlineState.Online));
            connections[2].DrainPresence().Should().BeEmpty();
            reconnected.DrainPresence().Should().Equal((subject.UserId, UserOnlineState.Online));
        }
        finally
        {
            foreach (var connection in connections)
                await connection.DisposeAsync();
        }
    }

    private static async Task WaitForOfflineAsync(
        IUserPresence presence, long userId, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (await presence.IsOnlineAsync(userId, timeout.Token))
            await Task.Delay(20, timeout.Token);
    }

    private static List<Signal>[] NewExpected(int count = 8)
        => Enumerable.Range(0, count).Select(_ => new List<Signal>()).ToArray();

    private static void AddExpected(List<Signal>[] expected, IEnumerable<int> recipients, Signal signal)
    {
        foreach (var recipient in recipients)
            expected[recipient].Add(signal);
    }

    private async Task AssertEventsAsync(IReadOnlyList<Observer> connections, List<Signal>[] expected, CancellationToken token)
    {
        var marker = Guid.NewGuid().ToString();
        var hub = Factory.Services.GetRequiredService<IHubContext<RealTimeHub>>();
        // A per-connection marker bounds negative assertions without relying on sleeps.
        await hub.Clients.Users(connections.Select(x => x.UserId.ToString()).Distinct().ToArray())
            .SendAsync("TestBarrier", marker, token);
        foreach (var connection in connections)
            await connection.WaitForMarkerAsync(marker, token);

        for (var i = 0; i < connections.Count; i++)
            connections[i].Drain().Should().Equal(expected[i], $"events for user {i}");
    }

    private sealed record TestGuild(long Id, long ChannelId, int[] Members, long WriterRoleId, long ReadRoleId)
    {
        public int[] Readers() => [Members[0], Members[1], Members[2], Members[4]];
    }

    private sealed record Signal(string Kind, long Id, long ChannelId = 0, long SenderId = 0,
        string? Content = null, string? Image = null, bool SignedImage = false);

    private sealed class TestImageStorage : IImageStorageService
    {
        public Task<ImageUploadResult> UploadGuildImageAsync(long guildId, Stream content, string fileName,
            string? contentType, CancellationToken cancellationToken = default)
            => Task.FromResult(new ImageUploadResult(true, new Uri("https://example.test/guild/image.png")));

        public Task<ImageUploadResult> UploadUserAvatarAsync(long userId, Stream content, string fileName,
            string? contentType, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DeleteAsync(string resourceName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class Observer : IAsyncDisposable
    {
        private readonly ConcurrentQueue<Signal> events = new();
        private readonly Channel<string> markers = Channel.CreateUnbounded<string>();
        private readonly Channel<long> online = Channel.CreateUnbounded<long>();
        private readonly Channel<(long UserId, UserOnlineState State)> presence = Channel.CreateUnbounded<(long, UserOnlineState)>();
        private readonly ConcurrentQueue<(long UserId, UserOnlineState State)> recordedPresence = new();

        public Observer(ApiWebApplicationFactory factory, UserClient user)
        {
            UserId = user.UserId;
            Hub = new HubConnectionBuilder()
                .AddJsonProtocol(options =>
                {
                    options.PayloadSerializerOptions.Converters.Add(
                        new SnowflakeIdJsonConverter(SnowflakeMode.Long));
                    options.PayloadSerializerOptions.Converters.Add(
                        new JsonStringEnumConverter());
                })
                .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/realtime"), options =>
                {
                    options.Transports = HttpTransportType.LongPolling;
                    options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                    options.AccessTokenProvider = () => Task.FromResult<string?>(user.AccessToken);
                })
                .Build();
            Hub.On<ChatMessageDto>("AddMessage", message =>
                events.Enqueue(new("add", message.Id, message.GuildChannelId, message.SenderId, message.Content)));
            Hub.On<ChatMessageDto>("EditMessage", message =>
                events.Enqueue(new("edit", message.Id, message.GuildChannelId, message.SenderId, message.Content)));
            Hub.On<long>("DeleteMessage", id => events.Enqueue(new("delete", id)));
            Hub.On<long, long, DateTime>("Typing", (channel, sender, _) =>
                events.Enqueue(new("typing", channel, SenderId: sender)));
            Hub.On<GuildDto>("JoinGuild", guild => events.Enqueue(new("join", guild.Id)));
            Hub.On<long>("LeaveGuild", guildId => events.Enqueue(new("leave", guildId)));
            Hub.On<GuildChannelDto>("AddedChannel", channel =>
                events.Enqueue(new("channel-add", channel.Id, channel.GuildId, Content: channel.Name)));
            Hub.On<long, long>("RemovedChannel", (guildId, channelId) =>
                events.Enqueue(new("channel-remove", channelId, guildId)));
            Hub.On<GuildProfileDto>("UpdatedGuildProfile", profile =>
            {
                var image = profile.Image is null ? null : new Uri(profile.Image);
                events.Enqueue(new("guild-profile", profile.Id, profile.MainChannelId ?? 0, Content: profile.Name,
                    Image: image?.AbsolutePath, SignedImage: image?.Query.Contains("sig=") == true));
            });
            Hub.On<UserProfileDto>("UpdatedProfile", profile =>
                events.Enqueue(new("user-profile", profile.Id, Content: profile.UserName)));
            Hub.On<long, UserOnlineState>("UserOnlineStateChanged", (id, state) =>
            {
                presence.Writer.TryWrite((id, state));
                recordedPresence.Enqueue((id, state));
                if (state == UserOnlineState.Online)
                    online.Writer.TryWrite(id);
            });
            Hub.On<string>("TestBarrier", marker => markers.Writer.TryWrite(marker));
        }

        public long UserId { get; }
        public HubConnection Hub { get; }

        public async Task StartAsync(CancellationToken token, bool expectOnline = true)
        {
            await Hub.StartAsync(token);
            if (expectOnline)
            {
                var id = await online.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
                id.Should().Be(UserId);
            }
        }

        public async Task WaitForMarkerAsync(string marker, CancellationToken token)
        {
            var received = await markers.Reader.ReadAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
            received.Should().Be(marker);
        }

        public List<Signal> Drain()
        {
            var result = new List<Signal>();
            while (events.TryDequeue(out var item))
                result.Add(item);
            return result;
        }

        public List<(long UserId, UserOnlineState State)> DrainPresence()
        {
            var result = new List<(long, UserOnlineState)>();
            while (recordedPresence.TryDequeue(out var item))
                result.Add(item);
            return result;
        }

        public async Task WaitForPresenceAsync(long userId, UserOnlineState state, CancellationToken token)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (true)
            {
                var item = await presence.Reader.ReadAsync(timeout.Token);
                if (item == (userId, state))
                    return;
            }
        }

        public ValueTask DisposeAsync() => Hub.DisposeAsync();
    }
}
