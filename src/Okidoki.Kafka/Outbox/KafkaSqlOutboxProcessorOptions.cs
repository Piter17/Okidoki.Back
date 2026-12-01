namespace Okidoki.Kafka.Outbox;

public sealed class KafkaSqlOutboxProcessorOptions
{
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(5);
}
