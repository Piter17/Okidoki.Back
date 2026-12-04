namespace Okidoki.Kafka;

public interface IRealTimeEnvelopeProducer
{
    Task<Guid> PublishAsync<TPayload>(
        RealTimeEnvelope<TPayload> envelope,
        CancellationToken cancellationToken = default
    );
}
