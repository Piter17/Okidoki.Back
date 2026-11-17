using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Infrastructure.RealTime;

namespace Okidoki.Api.Tests;

public sealed class OnlineCacheTests
{
    [Fact]
    public async Task RoleMembershipChangesAreScopedAndIdempotent()
    {
        IOnlineCache cache = new OnlineCache(new InMemoryUserPresence(), NullLogger<OnlineCache>.Instance);
        await cache.InitGuildAsync(new GuildCacheEntry(1, [10, 11], new()
        {
            [2] = new GuildRoleCacheEntry(1, 2, "role", Permissions.ReadContent, [11]),
            [3] = new GuildRoleCacheEntry(1, 3, "other", Permissions.None, [10]),
        }, []));

        cache.AddUserToRole(1, 2, 10).Should().BeTrue();
        cache.AddUserToRole(1, 2, 10).Should().BeTrue();
        var dump = cache.Dump();
        dump.Guilds[1].Roles[2].Users.Should().BeEquivalentTo([10L, 11L]);
        dump.Guilds[1].Roles[3].Users.Should().BeEquivalentTo([10L]);

        cache.RemoveUserFromRole(1, 2, 10).Should().BeTrue();
        cache.RemoveUserFromRole(1, 2, 10).Should().BeTrue();
        cache.Dump().Guilds[1].Roles[2].Users.Should().BeEquivalentTo([11L]);
        dump.Guilds[1].Roles[2].Users.Should().BeEquivalentTo([10L, 11L]);
    }

    [Fact]
    public async Task RoleMembershipChangesReportUnknownGuildOrRole()
    {
        IOnlineCache cache = new OnlineCache(new InMemoryUserPresence(), NullLogger<OnlineCache>.Instance);
        await cache.InitGuildAsync(new GuildCacheEntry(1, [], new()
        {
            [2] = new GuildRoleCacheEntry(1, 2, "role", Permissions.None, []),
        }, []));

        cache.AddUserToRole(99, 2, 10).Should().BeFalse();
        cache.RemoveUserFromRole(99, 2, 10).Should().BeFalse();
        cache.AddUserToRole(1, 99, 10).Should().BeFalse();
        cache.RemoveUserFromRole(1, 99, 10).Should().BeFalse();
        cache.Dump().Guilds[1].Roles[2].Users.Should().BeEmpty();
    }
}
