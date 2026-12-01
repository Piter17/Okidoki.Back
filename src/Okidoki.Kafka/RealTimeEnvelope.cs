using System.Text.Json;

namespace Okidoki.Kafka;

public sealed record RealTimeEnvelope<TPayload>(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredAtUtc,
    int SchemaVersion,
    TPayload Payload
)
{
    public const int CurrentSchemaVersion = 1;

    public static RealTimeEnvelope<TPayload> Create(
        string eventType,
        TPayload payload,
        Guid? eventId = null,
        DateTimeOffset? occurredAtUtc = null,
        int schemaVersion = CurrentSchemaVersion
    )
    {
        var envelope = new RealTimeEnvelope<TPayload>(
            eventId ?? Guid.NewGuid(),
            eventType,
            occurredAtUtc ?? DateTimeOffset.UtcNow,
            schemaVersion,
            payload
        );
        envelope.Validate();
        return envelope;
    }

    public void Validate()
    {
        if (EventId == Guid.Empty)
            throw new InvalidRealTimeEnvelopeException("EventId must be non-empty.");
        if (string.IsNullOrWhiteSpace(EventType))
            throw new InvalidRealTimeEnvelopeException("EventType must be non-empty.");
        if (OccurredAtUtc == default)
            throw new InvalidRealTimeEnvelopeException("OccurredAtUtc must be set.");
        if (SchemaVersion != CurrentSchemaVersion)
            throw new InvalidRealTimeEnvelopeException(
                $"Unsupported envelope schema version {SchemaVersion}."
            );
        if (Payload is null)
            throw new InvalidRealTimeEnvelopeException("Payload must be set.");
    }
}

public static class RealTimeEnvelopeSerializer
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static string Serialize<TPayload>(RealTimeEnvelope<TPayload> envelope)
    {
        envelope.Validate();
        return JsonSerializer.Serialize(envelope, JsonOptions);
    }

    public static RealTimeEnvelope<TPayload> Deserialize<TPayload>(string payload)
    {
        RealTimeEnvelope<TPayload> envelope;
        try
        {
            envelope =
                JsonSerializer.Deserialize<RealTimeEnvelope<TPayload>>(payload, JsonOptions)
                ?? throw new InvalidRealTimeEnvelopeException("The Kafka message is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidRealTimeEnvelopeException(
                "The Kafka message is not a valid real-time envelope.",
                exception
            );
        }

        envelope.Validate();
        return envelope;
    }
}

public sealed class InvalidRealTimeEnvelopeException(
    string message,
    Exception? innerException = null
) : Exception(message, innerException);
