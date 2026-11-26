using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Diagnostics;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.Domain.Authorization;
using Okidoki.Infrastructure.Data;

namespace Okidoki.Api.Tests;

public sealed class GuildRoleHierarchyTests(ApiWebApplicationFactory factory, ITestOutputHelper output)
    : BaseIntegrationTest(factory, output), IClassFixture<ApiWebApplicationFactory>
{
    [Fact]
    public async Task ReorderingHandlesDeletedRolesAndRejectsInvalidAnchors()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("order-owner");
        var outsider = await RegisterAsync("order-outsider");
        var guild = await owner.CreateGuild("role-order");
        var otherGuild = await outsider.CreateGuild("other-order");
        var otherRole = await outsider.CreateRole(otherGuild.Id, "other", GuildPermissions.None);
        var first = await owner.CreateRole(guild.Id, "first", GuildPermissions.None);
        var second = await owner.CreateRole(guild.Id, "second", GuildPermissions.None);
        var third = await owner.CreateRole(guild.Id, "third", GuildPermissions.None);
        var fourth = await owner.CreateRole(guild.Id, "fourth", GuildPermissions.None);
        var everyone = guild.Roles!.Single(role => role.IsEveryone == true);

        (await MoveAsync(owner, third.Id, first.Id, token)).Should().Be(HttpStatusCode.NoContent);
        await AssertOrderAsync(owner, guild.Id, first.Id, third.Id, second.Id, fourth.Id, everyone.Id);
        (await MoveAsync(owner, first.Id, fourth.Id, token)).Should().Be(HttpStatusCode.NoContent);
        await AssertOrderAsync(owner, guild.Id, third.Id, second.Id, fourth.Id, first.Id, everyone.Id);
        (await owner.MoveRoleStatus(first.Id, null, token)).Should().Be(HttpStatusCode.NoContent);
        await AssertOrderAsync(owner, guild.Id, first.Id, third.Id, second.Id, fourth.Id, everyone.Id);

        (await owner.RemoveRoleStatus(second.Id, token)).Should().Be(HttpStatusCode.NoContent);
        (await MoveAsync(owner, first.Id, second.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await MoveAsync(owner, second.Id, first.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await MoveAsync(owner, first.Id, otherRole.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await MoveAsync(owner, first.Id, everyone.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await MoveAsync(owner, everyone.Id, null, token)).Should().Be(HttpStatusCode.NotFound);
        (await MoveAsync(owner, first.Id, first.Id, token)).Should().Be(HttpStatusCode.NotFound);
        using (var client = Factory.CreateClient())
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", owner.AccessToken);
            using var invalid = await client.PutAsJsonAsync($"/api/guilds/roles/{first.Id}/position", new { }, token);
            invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        await AssertOrderAsync(owner, guild.Id, first.Id, third.Id, fourth.Id, everyone.Id);

        (await MoveAsync(owner, first.Id, fourth.Id, token)).Should().Be(HttpStatusCode.NoContent);
        var roles = (await owner.GetGuild(guild.Id)).Roles!;
        roles.Select(role => role.Id).Should().Equal(third.Id, fourth.Id, first.Id, everyone.Id);
        roles.Select(role => role.Priority).Should().Equal(3, 2, 1, 0);
        var newRole = await owner.CreateRole(guild.Id, "new", GuildPermissions.None);
        await AssertOrderAsync(owner, guild.Id, third.Id, fourth.Id, first.Id, newRole.Id, everyone.Id);
    }

    [Fact]
    public async Task HierarchyRestrictsRoleChangesReorderingAndKicks()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("hierarchy-owner");
        var admin = await RegisterAsync("hierarchy-admin");
        var equal = await RegisterAsync("hierarchy-equal");
        var lower = await RegisterAsync("hierarchy-lower");
        var higher = await RegisterAsync("hierarchy-higher");
        var ordinary = await RegisterAsync("hierarchy-ordinary");
        var outsider = await RegisterAsync("hierarchy-outsider");
        var guild = await owner.CreateGuild("role-hierarchy");
        var invite = await owner.CreateGuildInvitation(guild.Id, 5);
        foreach (var member in new[] { admin, equal, lower, higher, ordinary })
            await member.JoinGuild(invite.Code);
        var highRole = await owner.CreateRole(guild.Id, "higher", GuildPermissions.None);
        var adminRole = await owner.CreateRole(guild.Id, "admin", GuildPermissions.Administrator);
        var middleRole = await owner.CreateRole(guild.Id, "middle", GuildPermissions.KickUser);
        var lowRole = await owner.CreateRole(guild.Id, "low", GuildPermissions.None);
        (await owner.AssignRoleStatus(highRole.Id, higher.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await owner.AssignRoleStatus(adminRole.Id, admin.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await owner.AssignRoleStatus(adminRole.Id, equal.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await owner.AssignRoleStatus(middleRole.Id, lower.UserId, token)).Should().Be(HttpStatusCode.NoContent);

        (await admin.AssignRoleStatus(lowRole.Id, lower.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await admin.UnassignRoleStatus(lowRole.Id, lower.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await admin.AssignRoleStatus(highRole.Id, lower.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.AssignRoleStatus(adminRole.Id, lower.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.AssignRoleStatus(lowRole.Id, equal.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.AssignRoleStatus(lowRole.Id, higher.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.AssignRoleStatus(lowRole.Id, owner.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.AssignRoleStatus(lowRole.Id, outsider.UserId, token)).Should().Be(HttpStatusCode.NotFound);

        (await admin.AssignRoleStatus(lowRole.Id, admin.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await admin.UnassignRoleStatus(lowRole.Id, admin.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await admin.UnassignRoleStatus(adminRole.Id, admin.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.AssignRoleStatus(highRole.Id, admin.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.RemoveRoleStatus(adminRole.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.RemoveRoleStatus(highRole.Id, token)).Should().Be(HttpStatusCode.NotFound);

        (await MoveAsync(admin, lowRole.Id, null, token)).Should().Be(HttpStatusCode.NotFound);
        (await MoveAsync(admin, lowRole.Id, highRole.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await MoveAsync(admin, adminRole.Id, middleRole.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await MoveAsync(admin, lowRole.Id, adminRole.Id, token)).Should().Be(HttpStatusCode.NoContent);

        (await owner.AssignRoleStatus(lowRole.Id, higher.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await admin.RemoveRoleStatus(lowRole.Id, token)).Should().Be(HttpStatusCode.NotFound);
        (await owner.UnassignRoleStatus(lowRole.Id, higher.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await admin.RemoveRoleStatus(lowRole.Id, token)).Should().Be(HttpStatusCode.NoContent);

        (await admin.KickUserStatus(guild.Id, admin.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.KickUserStatus(guild.Id, owner.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.KickUserStatus(guild.Id, equal.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await admin.KickUserStatus(guild.Id, higher.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await lower.KickUserStatus(guild.Id, admin.UserId, token)).Should().Be(HttpStatusCode.NotFound);
        (await lower.KickUserStatus(guild.Id, ordinary.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await admin.KickUserStatus(guild.Id, lower.UserId, token)).Should().Be(HttpStatusCode.NoContent);
        (await owner.KickUserStatus(guild.Id, higher.UserId, token)).Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ConcurrentMovesAndCreationsKeepDistinctPriorities()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("order-concurrent-owner");
        var guild = await owner.CreateGuild("concurrent-order");
        var first = await owner.CreateRole(guild.Id, "first", GuildPermissions.None);
        var second = await owner.CreateRole(guild.Id, "second", GuildPermissions.None);
        var creations = Enumerable.Range(0, 4)
            .Select(index => owner.CreateRole(guild.Id, $"concurrent-{index}", GuildPermissions.None));
        var moves = new[]
        {
            MoveAsync(owner, second.Id, null, token),
            MoveAsync(owner, first.Id, second.Id, token),
        };
        var created = await Task.WhenAll(creations);
        (await Task.WhenAll(moves)).Should().OnlyContain(status => status == HttpStatusCode.NoContent);

        var roles = (await owner.GetGuild(guild.Id)).Roles!;
        roles.Select(role => role.Id).Should().BeEquivalentTo(
            created.Select(role => role.Id).Concat([first.Id, second.Id, guild.Roles!.Single(role => role.IsEveryone == true).Id]));
        roles.Select(role => role.Priority).Should().Equal(Enumerable.Range(0, roles.Count).Reverse().Select(value => (int?)value));
        roles.Last().IsEveryone.Should().BeTrue();
    }

    [Fact]
    public async Task KickRechecksPermissionsAfterWaitingForGuildMutation()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await RegisterAsync("hierarchy-race-owner");
        var admin = await RegisterAsync("hierarchy-race-admin");
        var target = await RegisterAsync("hierarchy-race-target");
        var guild = await owner.CreateGuild("hierarchy-race");
        var invitation = await owner.CreateGuildInvitation(guild.Id, 2);
        await admin.JoinGuild(invitation.Code);
        await target.JoinGuild(invitation.Code);
        var adminRole = await owner.CreateRole(guild.Id, "admin", GuildPermissions.Administrator);
        (await owner.AssignRoleStatus(adminRole.Id, admin.UserId, token)).Should().Be(HttpStatusCode.NoContent);

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var resource = $"Okidoki.GuildMutation:{guild.Id}";
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {resource},
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
            IF @result < 0 THROW 51001, 'Could not acquire the guild mutation lock.', 1;
            """, token);
        var kick = admin.KickUserStatus(guild.Id, target.UserId, token);
        var elapsed = Stopwatch.StartNew();
        var waiting = 0;
        while (elapsed.Elapsed < TimeSpan.FromSeconds(15))
        {
            waiting = await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value]
                FROM sys.dm_tran_locks
                WHERE resource_type = 'APPLICATION' AND request_status = 'WAIT'
                    AND resource_database_id = DB_ID()
                """).SingleAsync(token);
            if (waiting > 0)
                break;
            await Task.Delay(100, token);
        }
        waiting.Should().BeGreaterThan(0);

        var membership = await db.GuildUsers.Include(member => member.Roles)
            .SingleAsync(member => member.GuildId == guild.Id && member.UserId == admin.UserId, token);
        membership.Roles.Remove(membership.Roles.Single(role => role.Id == adminRole.Id));
        db.GuildAuthorizationOutbox.Add(new GuildAuthorizationOutboxMessage
        {
            GuildId = guild.Id,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        (await kick).Should().Be(HttpStatusCode.NotFound);
        (await owner.GetGuild(guild.Id)).MemberCount.Should().Be(3);
    }

    private async Task<HttpStatusCode> MoveAsync(UserClient user, long roleId, long? belowRoleId, CancellationToken token)
    {
        using var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        using var response = await client.PutAsJsonAsync(
            $"/api/guilds/roles/{roleId}/position", new { belowRoleId }, token);
        return response.StatusCode;
    }

    private static async Task AssertOrderAsync(UserClient owner, long guildId, params long[] expected)
    {
        var roles = (await owner.GetGuild(guildId)).Roles!;
        roles.Select(role => role.Id).Should().Equal(expected);
    }
}
