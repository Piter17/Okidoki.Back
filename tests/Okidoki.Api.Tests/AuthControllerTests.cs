using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Infrastructure.Base;
using Okidoki.App.Infrastructure.Guards;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;
using System.Net;

namespace Okidoki.Api.Tests;

public sealed class AuthControllerTests(ApiWebApplicationFactory factory,
    ITestOutputHelper output)
    : BaseIntegrationTest(factory, output),
        IClassFixture<ApiWebApplicationFactory>
{
    [RequiresPermission(Permissions.KickUser | Permissions.BanUser)]
    private sealed record MultiPermissionOperation(long ChannelId) : IGuildOperation;

    [Fact]
    public async Task OnlineCacheTest()
    {
        var dump = cache.Dump();
        dump.Guilds.Should().BeEmpty();
        dump.Users.Should().BeEmpty();

        var tUsers = await Task.WhenAll(
            Enumerable.Range(1, 10)
                .Select((x) => RegisterAsync($"usr_{x}")));

        var userIds = tUsers.Select(x => x.UserId);
        Output.WriteLine($"userIds: {string.Join(", ", userIds)}");

        dump = cache.Dump();
        userIds.Should().HaveCount(10).And.BeEquivalentTo(dump.Users.Keys);

        var g1 = await tUsers[0].CreateGuild("g_1");
        g1.Name.Should().Be("g_1");

        dump = cache.Dump();
        dump.Guilds.Should().ContainKey(g1.Id);
        dump.GetGuildUsers(g1.Id).Should().Contain(tUsers[0].UserId);

        var g1i = await tUsers[0].CreateGuildInvitation(g1.Id, 3);
        g1i.Code.Should().HaveLength(10);

        await tUsers[1].JoinGuild(g1i.Code);

        dump = cache.Dump();
        dump.GetGuildUsers(g1.Id).Should().Contain([tUsers[0].UserId, tUsers[1].UserId]);

        await tUsers[2].JoinGuild(g1i.Code);
        await tUsers[3].JoinGuild(g1i.Code);

        dump = cache.Dump();
        dump.GetGuildUsers(g1.Id).Should().Contain([tUsers[0].UserId, tUsers[1].UserId, tUsers[2].UserId, tUsers[3].UserId]);

        Output.WriteLine($"g1 roles: {string.Join(", ", dump.Guilds[g1.Id].Roles)}");

        var g1_1 = await tUsers[0].GetGuild(g1.Id);

        Output.WriteLine($"g1 roles: {string.Join(", ", g1_1.Roles.Select(x => $"{x.Name} - {x.Id}"))}");

        const Permissions g1_role1_perm = Permissions.ReadContent | Permissions.SendMessages | Permissions.SendAttachments | Permissions.KickUser;

        var g1_role1 = await tUsers[0].CreateRole(g1.Id, "role1", g1_role1_perm);

        g1_1 = await tUsers[0].GetGuild(g1.Id);

        Output.WriteLine($"g1 roles: {string.Join(", ", g1_1.Roles.Select(x => $"{x.Name} - {x.Id}"))}");

        dump = cache.Dump();
        var g1_r1d = dump.Guilds[g1_1.Id].Roles[g1_role1.Id];
        g1_r1d.Permissions.Should().Be(g1_role1_perm);

        Output.WriteLine($"g1_r1d.Perm: {g1_r1d.Permissions}");

        await using var scope = Factory.Services.CreateAsyncScope();
        var guildService = scope.ServiceProvider.GetRequiredService<IGuildService>();
        var guildRepository = scope.ServiceProvider.GetRequiredService<IGuildRepository>();
        var memberId = tUsers[1].UserId;
        var nonMemberId = tUsers[4].UserId;
        var cancellationToken = TestContext.Current.CancellationToken;

        (await guildService.AssignRoleAsync(nonMemberId, g1_role1.Id, cancellationToken)).Should().BeFalse();
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEmpty();

        (await guildService.AssignRoleAsync(memberId, g1_role1.Id, cancellationToken)).Should().BeTrue();
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEquivalentTo([memberId]);
        (await guildRepository.GetCacheAsync(g1.Id, cancellationToken)).Roles[g1_role1.Id].Users.Should().BeEquivalentTo([memberId]);

        cache.RemoveRole(g1.Id, g1_role1.Id);
        (await guildService.AssignRoleAsync(memberId, g1_role1.Id, cancellationToken)).Should().BeTrue();
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEquivalentTo([memberId]);

        (await guildService.UnassignRoleAsync(memberId, g1_role1.Id, cancellationToken)).Should().BeTrue();
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEmpty();
        (await guildRepository.GetCacheAsync(g1.Id, cancellationToken)).Roles[g1_role1.Id].Users.Should().BeEmpty();
        (await guildService.UnassignRoleAsync(memberId, g1_role1.Id, cancellationToken)).Should().BeFalse();

        (await guildService.AssignRoleAsync(memberId, g1_role1.Id, cancellationToken)).Should().BeTrue();
        cache.RemoveRole(g1.Id, g1_role1.Id);
        (await guildService.UnassignRoleAsync(memberId, g1_role1.Id, cancellationToken)).Should().BeTrue();
        cache.Dump().Guilds[g1.Id].Roles[g1_role1.Id].Users.Should().BeEmpty();

        var channelId = g1.Channels!.First().Id;
        var authorization = scope.ServiceProvider.GetRequiredService<IGuildAuthorizationService>();
        var userContext = new UserContext { UserId = memberId };
        var guard = new GuildChannelGuard<MultiPermissionOperation>(userContext, cache, authorization);
        var operation = new MultiPermissionOperation(channelId);

        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeTrue();
        (await guildService.AssignRoleAsync(memberId, g1_role1.Id, cancellationToken)).Should().BeTrue();
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeTrue();

        var banRole = await tUsers[0].CreateRole(g1.Id, "ban", Permissions.BanUser);
        (await guildService.AssignRoleAsync(memberId, banRole.Id, cancellationToken)).Should().BeTrue();
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeFalse();
        (await guildService.UnassignRoleAsync(memberId, banRole.Id, cancellationToken)).Should().BeTrue();
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeTrue();

        userContext.UserId = tUsers[0].UserId;
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeFalse();
        userContext.UserId = nonMemberId;
        (await guard.DecideAsync(operation, cancellationToken)).IsDenied.Should().BeTrue();
        (await guard.DecideAsync(new MultiPermissionOperation(-1), cancellationToken)).IsDenied.Should().BeTrue();

        (await tUsers[1].GetMessagesStatus(channelId, cancellationToken)).Should().Be(HttpStatusCode.OK);
        (await tUsers[4].GetMessagesStatus(channelId, cancellationToken)).Should().Be(HttpStatusCode.Forbidden);
        (await guildService.UnassignRoleAsync(memberId, g1_role1.Id, cancellationToken)).Should().BeTrue();
        var everyoneRoleId = g1.Roles!.Single(role => role.Name == "everyone").Id;
        (await guildService.UnassignRoleAsync(memberId, everyoneRoleId, cancellationToken)).Should().BeTrue();
        (await tUsers[1].GetMessagesStatus(channelId, cancellationToken)).Should().Be(HttpStatusCode.Forbidden);
        
        // dump.get(g1.Id).Should().Contain([tUsers[0].UserId, tUsers[1].UserId, tUsers[2].UserId, tUsers[3].UserId]);

    }
}
