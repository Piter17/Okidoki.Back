using System.Globalization;
using Confluent.Kafka;

namespace Okidoki.Kafka;

public sealed class KafkaConsumerOptions
{
    public const string DefaultGroupIdPrefix = "okidoki-realtime";

    public required string BootstrapServers { get; init; }
    public required string Topic { get; init; }
    public required int InstanceId { get; init; }
    public string GroupIdPrefix { get; init; } = DefaultGroupIdPrefix;
    public string ClientId { get; init; } = "okidoki-realtime-consumer";
    public AutoOffsetReset AutoOffsetReset { get; init; } = AutoOffsetReset.Latest;
    public int SessionTimeoutMilliseconds { get; init; } = 30_000;

    public string GetGroupId()
    {
        var prefix = KafkaProducerOptions.Require(GroupIdPrefix, nameof(GroupIdPrefix));
        if (InstanceId <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(InstanceId),
                "InstanceId must be positive.");
        return $"{prefix}.{InstanceId.ToString(CultureInfo.InvariantCulture)}";
    }

    internal ConsumerConfig ToConfig() =>
        new()
        {
            BootstrapServers = KafkaProducerOptions.Require(
                BootstrapServers,
                nameof(BootstrapServers)
            ),
            GroupId = GetGroupId(),
            ClientId = ClientId,
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false,
            AutoOffsetReset = AutoOffsetReset,
            SessionTimeoutMs = SessionTimeoutMilliseconds,
        };
}
