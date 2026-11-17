using System.Text.Json;
using AwesomeAssertions;
using Okidoki.Domain.Authorization;
using Okidoki.Redis;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Okidoki.Api.Tests;

public sealed class RedisGuildAuthorizationStoreTests : IAsyncLifetime
{
    private readonly RedisContainer container = new RedisBuilder("redis:7.4-alpine").Build();
    private ConnectionMultiplexer connection = null!;
    private ConnectionMultiplexer otherConnection = null!;

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        connection = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
        otherConnection = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
    }

    public async ValueTask DisposeAsync()
    {
        if (otherConnection is not null)
            await otherConnection.DisposeAsync();
        if (connection is not null)
            await connection.DisposeAsync();
        await container.DisposeAsync();
    }

    [Fact]
    public async Task SnapshotsAreSharedAcrossConnectionsAndIsolatedByNamespace()
    {
        var writer = new RedisGuildAuthorizationStore(connection, "test");
        var reader = new RedisGuildAuthorizationStore(otherConnection, "test");
        var otherNamespace = new RedisGuildAuthorizationStore(otherConnection, "other");
        var snapshot = new GuildAuthorizationSnapshot(1, 10, [10, 11],
        [
            new GuildAuthorizationRole(2, Permissions.ReadContent | Permissions.SendMessages, [10, 11]),
            new GuildAuthorizationRole(3, Permissions.KickUser, [11]),
        ]);

        (await reader.GetAsync(1)).Should().BeNull();
        (await writer.SetAsync(snapshot, 1)).Should().BeTrue();
        (await reader.GetAsync(1)).Should().BeEquivalentTo(snapshot);
        (await reader.GetAsync(2)).Should().BeNull();
        (await otherNamespace.GetAsync(1)).Should().BeNull();

        var updated = snapshot with { MemberIds = [10], Roles = [] };
        (await writer.SetAsync(updated, 2)).Should().BeTrue();
        (await reader.GetAsync(1)).Should().BeEquivalentTo(updated);
        (await writer.SetAsync(snapshot, 1)).Should().BeFalse();
        (await reader.DeleteAsync(1, 3)).Should().BeTrue();
        (await writer.GetAsync(1)).Should().BeNull();
        (await writer.SetAsync(snapshot, 2)).Should().BeFalse();
        (await reader.DeleteAsync(1, 3)).Should().BeFalse();

        (await writer.SetAsync(snapshot, 9007199254740993)).Should().BeTrue();
        (await writer.SetAsync(updated, 9007199254740992)).Should().BeFalse();
        (await reader.GetAsync(1)).Should().BeEquivalentTo(snapshot);
    }

    [Fact]
    public async Task InvalidSnapshotIsNotTreatedAsACacheMiss()
    {
        var store = new RedisGuildAuthorizationStore(connection, "test");
        var db = connection.GetDatabase();
        await db.HashSetAsync("test:authorization:guild:v1:1", "payload", "{invalid json");

        await store.Invoking(x => x.GetAsync(1)).Should().ThrowAsync<JsonException>();
        await db.HashSetAsync("test:authorization:guild:v1:1", "payload", """{"GuildId":2,"OwnerId":10,"MemberIds":[],"Roles":[]}""");
        await store.Invoking(x => x.GetAsync(1)).Should().ThrowAsync<JsonException>();
        await db.HashSetAsync("test:authorization:guild:v1:1", "payload", """{"GuildId":1,"OwnerId":10,"MemberIds":null,"Roles":[]}""");
        await store.Invoking(x => x.GetAsync(1)).Should().ThrowAsync<JsonException>();
        await db.HashSetAsync("test:authorization:guild:v1:1", "payload", """{"GuildId":1,"MemberIds":[],"Roles":[]}""");
        await store.Invoking(x => x.GetAsync(1)).Should().ThrowAsync<JsonException>();
    }
}
