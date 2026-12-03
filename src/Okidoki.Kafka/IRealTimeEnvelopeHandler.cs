namespace Okidoki.Kafka;

public interface IRealTimeEnvelopeHandler<TPayload>
{
    Task HandleAsync(
        RealTimeEnvelope<TPayload> envelope,
        RealTimeMessageMetadata metadata,
        CancellationToken cancellationToken = default
    );
}

public sealed record RealTimeMessageMetadata(
    string Topic,
    int Partition,
    long Offset,
    string Key,
    DateTimeOffset? TimestampUtc
);
