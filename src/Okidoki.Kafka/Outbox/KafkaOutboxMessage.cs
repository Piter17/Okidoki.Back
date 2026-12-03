namespace Okidoki.Kafka.Outbox;

public sealed class KafkaOutboxMessage
{
    public long Id { get; set; }
    public Guid EventId { get; set; }
    public required string EventType { get; set; }
    public required string Payload { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset NextAttemptAtUtc { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset? LastAttemptAtUtc { get; set; }
    public string? LastError { get; set; }

    public static KafkaOutboxMessage FromEnvelope<TPayload>(
        RealTimeEnvelope<TPayload> envelope,
        DateTimeOffset? createdAtUtc = null
    )
    {
        envelope.Validate();
        var created = createdAtUtc ?? DateTimeOffset.UtcNow;
        return new KafkaOutboxMessage
        {
            EventId = envelope.EventId,
            EventType = envelope.EventType,
            Payload = RealTimeEnvelopeSerializer.Serialize(envelope),
            OccurredAtUtc = envelope.OccurredAtUtc,
            CreatedAtUtc = created,
            NextAttemptAtUtc = created,
        };
    }
}
