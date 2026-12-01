using Okidoki.Infrastructure.Data;
using Okidoki.Kafka;
using Okidoki.Kafka.Outbox;

namespace Okidoki.Api.Hubs;

public sealed class KafkaOutboxWorker(
    IServiceScopeFactory scopeFactory,
    KafkaSqlOutboxProcessorOptions options,
    ILogger<KafkaOutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = false;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = new KafkaSqlOutboxProcessor(
                    scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                    scope.ServiceProvider.GetRequiredService<IRealTimeEnvelopeProducer>(),
                    options,
                    TimeProvider.System);
                processed = await processor.ProcessOneAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to publish a Kafka real-time outbox message.");
            }

            if (!processed)
                await Task.Delay(options.RetryDelay, stoppingToken);
        }
    }
}
