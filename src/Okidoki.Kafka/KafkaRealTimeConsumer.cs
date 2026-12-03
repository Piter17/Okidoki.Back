using System.Text;
using Confluent.Kafka;

namespace Okidoki.Kafka;

public sealed class KafkaRealTimeConsumer<TPayload> : IDisposable
{
    private readonly string topic;
    private readonly IConsumer<string, byte[]> consumer;

    public KafkaRealTimeConsumer(KafkaConsumerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        topic = KafkaProducerOptions.Require(options.Topic, nameof(options.Topic));
        consumer = new ConsumerBuilder<string, byte[]>(options.ToConfig()).Build();
    }

    public async Task ConsumeAsync(
        IRealTimeEnvelopeHandler<TPayload> handler,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(handler);
        consumer.Subscribe(topic);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                ConsumeResult<string, byte[]> result;
                try
                {
                    result = consumer.Consume(cancellationToken);
                }
                catch (ConsumeException exception)
                {
                    throw new KafkaRealTimeConsumeException(
                        "Kafka could not consume a real-time message.",
                        exception
                    );
                }

                if (result.Message.Value is null)
                    throw CreateEnvelopeException(result, "The Kafka message body is empty.");

                RealTimeEnvelope<TPayload> envelope;
                try
                {
                    envelope = RealTimeEnvelopeSerializer.Deserialize<TPayload>(
                        Encoding.UTF8.GetString(result.Message.Value)
                    );
                }
                catch (Exception exception)
                    when (exception is InvalidRealTimeEnvelopeException or DecoderFallbackException)
                {
                    throw CreateEnvelopeException(
                        result,
                        "The Kafka message body is not a valid real-time envelope.",
                        exception
                    );
                }

                if (
                    !string.Equals(
                        result.Message.Key,
                        envelope.EventId.ToString("D"),
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    throw CreateEnvelopeException(
                        result,
                        "The Kafka message key does not match its event id."
                    );
                }

                var metadata = new RealTimeMessageMetadata(
                    result.Topic,
                    result.Partition.Value,
                    result.Offset.Value,
                    result.Message.Key,
                    result.Message.Timestamp.Type == TimestampType.NotAvailable
                        ? null
                        : result.Message.Timestamp.UtcDateTime
                );

                await handler.HandleAsync(envelope, metadata, cancellationToken);
                consumer.StoreOffset(result);
                consumer.Commit(result);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown. The last successfully committed offset is retained.
        }
    }

    private static KafkaRealTimeEnvelopeException CreateEnvelopeException(
        ConsumeResult<string, byte[]> result,
        string message,
        Exception? innerException = null
    ) =>
        new(
            result.Topic,
            result.Partition.Value,
            result.Offset.Value,
            message,
            innerException
        );

    public void Dispose()
    {
        consumer.Close();
        consumer.Dispose();
    }
}

public sealed class KafkaRealTimeConsumeException(
    string message,
    Exception? innerException = null
) : Exception(message, innerException);

public sealed class KafkaRealTimeEnvelopeException(
    string topic,
    int partition,
    long offset,
    string message,
    Exception? innerException = null
) : Exception($"{message} ({topic}[{partition}] at offset {offset})", innerException)
{
    public string Topic { get; } = topic;
    public int Partition { get; } = partition;
    public long Offset { get; } = offset;
}
