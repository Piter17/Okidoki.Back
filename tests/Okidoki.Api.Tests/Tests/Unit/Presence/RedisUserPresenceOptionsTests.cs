using System.Reflection;
using Okidoki.Redis;
using StackExchange.Redis;

namespace Okidoki.Api.Tests.Tests.Unit.Presence;

public sealed class RedisUserPresenceOptionsTests
{
    [Theory]
    [InlineData(9, true)]
    [InlineData(10, false)]
    [InlineData(30, false)]
    [InlineData(0, false)]
    public void HeartbeatMustBePositiveAndShorterThanLease(int heartbeatSeconds, bool valid)
    {
        var connection = DispatchProxy.Create<IConnectionMultiplexer, ConnectionProxy>();
        var options = new RedisUserPresenceOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(10),
            HeartbeatInterval = TimeSpan.FromSeconds(heartbeatSeconds),
        };

        var create = () => new RedisUserPresence(connection, "presence", "instance", options);
        if (valid)
            create.Should().NotThrow();
        else
            create.Should().Throw<ArgumentOutOfRangeException>()
                .Which.ParamName.Should().Be(nameof(options.HeartbeatInterval));
    }

    public class ConnectionProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }
}
