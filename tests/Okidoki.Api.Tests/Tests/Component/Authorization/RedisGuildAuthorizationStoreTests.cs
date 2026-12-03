using System.Text.Json;
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

using Okidoki.App.Exceptions;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Redis;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Okidoki.Api.Tests.Tests.Component.Authorization;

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
        var snapshot = new GuildAuthorizationSnapshot(1, 10, [10, 11], GuildPermissions.None,
        [
            new GuildAuthorizationRole(2, GuildPermissions.ReadContent | GuildPermissions.SendMessages, [10, 11]),
            new GuildAuthorizationRole(3, GuildPermissions.KickUser, [11]),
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
        await db.HashSetAsync("test:authorization:guild:v1:1", "payload", """{"GuildId":1,"OwnerId":10,"MemberIds":[10],"Roles":[]}""");
        await store.Invoking(x => x.GetAsync(1)).Should().ThrowAsync<JsonException>();
    }

    [Fact]
    public async Task AuthorizationUsesOwnerMembershipAndCombinedRolePermissions()
    {
        var store = new RedisGuildAuthorizationStore(connection, "authorization-test");
        using var metrics = new GuildAuthorizationMetrics();
        var source = new RedisGuildAuthorizationDataSource(store, metrics);
        var authorization = new GuildAuthorizationService(source, source);
        var snapshot = new GuildAuthorizationSnapshot(5, 10, [10, 11], GuildPermissions.ReadContent,
        [
            new GuildAuthorizationRole(2, GuildPermissions.SendMessages, [11]),
        ]);
        await store.SetAsync(snapshot, 1);

        await authorization.EnsurePermissionAsync(
            10, 5, GuildPermissions.SendMessages, TestContext.Current.CancellationToken);
        await authorization.EnsurePermissionAsync(
            11, 5, GuildPermissions.ReadContent | GuildPermissions.SendMessages, TestContext.Current.CancellationToken);

        await authorization.Invoking(x => x.EnsurePermissionAsync(
                11, 5, GuildPermissions.ReadContent | GuildPermissions.PingEveryone, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<GuildPermissionDeniedException>();
        await authorization.Invoking(x => x.EnsurePermissionAsync(
                12, 5, GuildPermissions.ReadContent, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<UnauthorizedAccessException>();

        var ownerWithoutMembership = snapshot with { MemberIds = [11] };
        await store.SetAsync(ownerWithoutMembership, 2);
        await authorization.Invoking(x => x.EnsurePermissionAsync(
                10, 5, GuildPermissions.SendMessages, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task AuthorizationFailsExplicitlyWhenSnapshotIsMissing()
    {
        using var metrics = new GuildAuthorizationMetrics();
        var source = new RedisGuildAuthorizationDataSource(
            new RedisGuildAuthorizationStore(connection, "missing-snapshot-test"), metrics);
        var authorization = new GuildAuthorizationService(source, source);

        await authorization.Invoking(x => x.EnsurePermissionAsync(
                11, 5, GuildPermissions.ReadContent, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*No Redis authorization snapshot exists*");
    }

    [Fact]
    public async Task MissingAndInvalidSnapshotsEmitDistinctErrorCounters()
    {
        var counts = new ConcurrentDictionary<(Meter Meter, string Name), long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == GuildAuthorizationMetrics.MeterName)
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
            counts.AddOrUpdate((instrument.Meter, instrument.Name), value, (_, old) => old + value));
        listener.Start();
        using var metrics = new GuildAuthorizationMetrics();
        var store = new RedisGuildAuthorizationStore(connection, "metrics-test");
        var source = new RedisGuildAuthorizationDataSource(store, metrics);
        var authorization = new GuildAuthorizationService(source, source);

        await authorization.Invoking(x => x.EnsurePermissionAsync(11, 5, GuildPermissions.ReadContent))
            .Should().ThrowAsync<InvalidOperationException>();
        await connection.GetDatabase().HashSetAsync("metrics-test:authorization:guild:v1:5", "payload", "{invalid json");
        await authorization.Invoking(x => x.EnsurePermissionAsync(11, 5, GuildPermissions.ReadContent))
            .Should().ThrowAsync<JsonException>();

        var matchingMeters = counts.Where(entry => entry.Key.Name == "guild_authorization.snapshot.missing"
            && entry.Value == 1
            && counts.TryGetValue((entry.Key.Meter, "guild_authorization.snapshot.read_errors"), out var errors)
            && errors == 1);
        matchingMeters.Should().ContainSingle();
    }
}
