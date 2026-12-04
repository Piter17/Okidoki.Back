using Confluent.Kafka;

namespace Okidoki.Kafka;

public sealed class KafkaProducerOptions
{
    public const string DefaultClientId = "okidoki-realtime";

    public required string BootstrapServers { get; init; }
    public required string Topic { get; init; }
    public string ClientId { get; init; } = DefaultClientId;
    public int MessageTimeoutMilliseconds { get; init; } = 30_000;

    internal ProducerConfig ToConfig() =>
        new()
        {
            BootstrapServers = Require(BootstrapServers, nameof(BootstrapServers)),
            ClientId = ClientId,
            Acks = Acks.All,
            EnableIdempotence = true,
            MessageTimeoutMs = MessageTimeoutMilliseconds,
        };

    internal static string Require(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{name} must be configured.", nameof(value));
        return value;
    }
}
