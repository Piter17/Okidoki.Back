using Okidoki.App.Contracts;
using Okidoki.Kafka;

namespace Okidoki.Api.Hubs;

public sealed class KafkaRealTimeConsumerWorker(
    KafkaConsumerOptions options,
    SignalRRealTimeDispatcher dispatcher,
    ILogger<KafkaRealTimeConsumerWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var consumer = new KafkaRealTimeConsumer<RealTimeDispatchEvent>(options);
        try
        {
            await consumer.ConsumeAsync(dispatcher, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogCritical(exception, "The Kafka real-time consumer stopped.");
            throw;
        }
    }
}
