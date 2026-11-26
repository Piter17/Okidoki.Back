using System.Net;

using Okidoki.Domain.Authorization;

namespace Okidoki.Api.Tests;

public sealed class MultiGuildMessagingTests(ApiWebApplicationFactory factory, ITestOutputHelper output)
    : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task EightAccountsInThreeGuildsRespectMembershipRolesAndMessageVisibility()
    {
        var token = TestContext.Current.CancellationToken;
        var users = new UserClient[8];
        for (var i = 0; i < users.Length; i++)
            users[i] = await RegisterAsync($"multi-guild-user-{i}");

        int[][] memberships =
        [
            [0, 1, 3, 4, 5],
            [1, 2, 4, 5, 6],
            [2, 0, 3, 6, 7],
        ];

        for (var guildIndex = 0; guildIndex < memberships.Length; guildIndex++)
        {
            var members = memberships[guildIndex].Select(index => users[index]).ToArray();
            var outsiders = users.Except(members).ToArray();
            var owner = members[0];
            var writer = members[1];
            var reader = members[2];
            var sendOnly = members[3];
            var ordinary = members[4];
            var guild = await owner.CreateGuild($"multi-guild-{guildIndex}");
            var channelId = guild.Channels!.First().Id;
            var invitation = await owner.CreateGuildInvitation(guild.Id, 4);
            foreach (var member in members.Skip(1))
                await member.JoinGuild(invitation.Code);
            (await owner.GetGuild(guild.Id)).MemberCount.Should().Be(5);

            await SetEveryonePermissionsAsync(guild.Id, GuildPermissions.None, token);
            var writerRole = await owner.CreateRole(guild.Id, "writer", GuildPermissions.ReadContent | GuildPermissions.SendMessages);
            var readerRole = await owner.CreateRole(guild.Id, "reader", GuildPermissions.ReadContent);
            var sendRole = await owner.CreateRole(guild.Id, "send-only", GuildPermissions.SendMessages);
            (await owner.AssignRoleStatus(writerRole.Id, writer.UserId, token)).Should().Be(HttpStatusCode.NoContent);
            (await owner.AssignRoleStatus(writerRole.Id, ordinary.UserId, token)).Should().Be(HttpStatusCode.NoContent);
            (await owner.AssignRoleStatus(readerRole.Id, reader.UserId, token)).Should().Be(HttpStatusCode.NoContent);
            (await owner.AssignRoleStatus(sendRole.Id, sendOnly.UserId, token)).Should().Be(HttpStatusCode.NoContent);

            var text = $"message from guild {guildIndex}";
            var (status, message) = await writer.SendMessage(channelId, text, token);
            status.Should().Be(HttpStatusCode.OK);
            message.Should().NotBeNull();
            message.SenderId.Should().Be(writer.UserId);
            var sendOnlyText = $"send-only message {guildIndex}";
            (await sendOnly.SendMessage(channelId, sendOnlyText, token)).Status.Should().Be(HttpStatusCode.OK);
            var ownerText = $"owner message {guildIndex}";
            var ordinaryText = $"member message {guildIndex}";
            (await owner.SendMessage(channelId, ownerText, token)).Status.Should().Be(HttpStatusCode.OK);
            (await ordinary.SendMessage(channelId, ordinaryText, token)).Status.Should().Be(HttpStatusCode.OK);
            string[] expectedMessages = [text, sendOnlyText, ownerText, ordinaryText];

            foreach (var viewer in new[] { owner, writer, reader, ordinary })
            {
                var messages = await viewer.GetMessages(channelId, token);
                messages.Select(item => item.Content).Should().BeEquivalentTo(expectedMessages);
            }

            (await sendOnly.GetMessagesStatus(channelId, token)).Should().Be(HttpStatusCode.NotFound);
            (await reader.SendMessage(channelId, "not allowed", token)).Status.Should().Be(HttpStatusCode.NotFound);
            (await reader.EditMessage(channelId, message.Id, token)).Should().Be(HttpStatusCode.NotFound);
            (await ordinary.DeleteMessage(channelId, message.Id, token)).Should().Be(HttpStatusCode.NotFound);
            (await reader.AssignRoleStatus(writerRole.Id, reader.UserId, token)).Should().Be(HttpStatusCode.NotFound);
            (await reader.CreateRoleStatus(guild.Id, GuildPermissions.Administrator, token)).Should().Be(HttpStatusCode.NotFound);

            foreach (var outsider in outsiders)
            {
                (await outsider.GetMessagesStatus(channelId, token)).Should().Be(HttpStatusCode.NotFound);
                (await outsider.SendMessage(channelId, "outside", token)).Status.Should().Be(HttpStatusCode.NotFound);
                (await outsider.AssignRoleStatus(writerRole.Id, outsider.UserId, token)).Should().Be(HttpStatusCode.NotFound);
            }

            (await owner.UnassignRoleStatus(writerRole.Id, writer.UserId, token)).Should().Be(HttpStatusCode.NoContent);
            (await writer.GetMessagesStatus(channelId, token)).Should().Be(HttpStatusCode.NotFound);
            (await writer.SendMessage(channelId, "revoked", token)).Status.Should().Be(HttpStatusCode.NotFound);
            (await owner.AssignRoleStatus(writerRole.Id, writer.UserId, token)).Should().Be(HttpStatusCode.NoContent);
            (await writer.GetMessages(channelId, token)).Select(item => item.Content)
                .Should().BeEquivalentTo(expectedMessages);
        }
    }
}
