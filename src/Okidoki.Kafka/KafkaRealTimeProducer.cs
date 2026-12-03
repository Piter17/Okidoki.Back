using System.Text;
using Confluent.Kafka;

namespace Okidoki.Kafka;

public sealed class KafkaRealTimeProducer : IRealTimeEnvelopeProducer, IDisposable
{
    private readonly string topic;
    private readonly IProducer<string, byte[]> producer;

    public KafkaRealTimeProducer(KafkaProducerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        topic = KafkaProducerOptions.Require(options.Topic, nameof(options.Topic));
        producer = new ProducerBuilder<string, byte[]>(options.ToConfig()).Build();
    }

    public async Task<Guid> PublishAsync<TPayload>(
        RealTimeEnvelope<TPayload> envelope,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(envelope);
        envelope.Validate();

        var eventId = envelope.EventId.ToString("D");
        var value = Encoding.UTF8.GetBytes(RealTimeEnvelopeSerializer.Serialize(envelope));
        var result = await producer.ProduceAsync(
            topic,
            new Message<string, byte[]>
            {
                Key = eventId,
                Value = value,
                Headers = CreateHeaders(envelope.EventType, envelope.SchemaVersion),
            },
            cancellationToken
        );

        if (result.Status != PersistenceStatus.Persisted)
            throw new KafkaException(
                new Error(
                    ErrorCode.Local_MsgTimedOut,
                    $"Kafka did not persist event {envelope.EventId}."
                )
            );

        return envelope.EventId;
    }

    private static Headers CreateHeaders(string eventType, int schemaVersion)
    {
        var headers = new Headers();
        headers.Add("event-type", Encoding.UTF8.GetBytes(eventType));
        headers.Add("schema-version", Encoding.UTF8.GetBytes(schemaVersion.ToString()));
        return headers;
    }

    public void Dispose() => producer.Dispose();
}
