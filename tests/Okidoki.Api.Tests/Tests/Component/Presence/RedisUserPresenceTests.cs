using Okidoki.Redis;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Okidoki.Api.Tests.Tests.Component.Presence;

public sealed class RedisUserPresenceTests : IAsyncLifetime
{
    private readonly RedisContainer container = new RedisBuilder("redis:7.4-alpine").Build();
    private ConnectionMultiplexer connection = null!;

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        connection = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
    }

    public async ValueTask DisposeAsync()
    {
        if (connection is not null)
            await connection.DisposeAsync();
        await container.DisposeAsync();
    }

    [Fact]
    public async Task TracksAtomicTransitionsAcrossInstances()
    {
        var first = new RedisUserPresence(connection, "presence-transition", "first");
        var second = new RedisUserPresence(connection, "presence-transition", "second");

        (await first.AddConnectionAsync(10, "one")).Should().BeTrue();
        (await first.AddConnectionAsync(10, "two")).Should().BeFalse();
        (await second.AddConnectionAsync(10, "three")).Should().BeFalse();
        (await second.AddConnectionAsync(11, "four")).Should().BeTrue();

        (await first.GetOnlineStatesAsync([10, 11, 12])).Should().BeEquivalentTo(
            new Dictionary<long, bool> { [10] = true, [11] = true, [12] = false });
        first.GetLocalConnectionIds(10).Should().BeEquivalentTo("one", "two");
        second.GetLocalConnectionIds(10).Should().BeEquivalentTo("three");

        (await first.RemoveConnectionAsync(10, "one")).Should().BeFalse();
        (await second.RemoveConnectionAsync(10, "three")).Should().BeFalse();
        (await first.RemoveConnectionAsync(10, "two")).Should().BeTrue();
        (await first.IsOnlineAsync(10)).Should().BeFalse();
    }

    [Fact]
    public async Task SweepsExpiredLeasesAndRefreshesLocalHeartbeats()
    {
        var options = new RedisUserPresenceOptions
        {
            LeaseDuration = TimeSpan.FromMilliseconds(200),
            HeartbeatInterval = TimeSpan.FromMilliseconds(50),
            SweepInterval = TimeSpan.FromMilliseconds(50),
        };
        var presence = new RedisUserPresence(connection, "presence-expiry", "instance", options);
        (await presence.AddConnectionAsync(20, "connection")).Should().BeTrue();

        await Task.Delay(75, TestContext.Current.CancellationToken);
        (await presence.HeartbeatAsync()).Should().Be(1);
        await Task.Delay(275, TestContext.Current.CancellationToken);

        (await presence.IsOnlineAsync(20)).Should().BeFalse();
        (await presence.SweepExpiredAsync()).Should().Equal(20);
        (await presence.HeartbeatAsync()).Should().Be(0);
        presence.GetLocalConnectionIds(20).Should().BeEmpty();
    }
}
