using Okidoki.Redis;

namespace Okidoki.Api.Initialization;

public sealed class GuildAuthorizationOutboxWorker(
    IServiceScopeFactory scopeFactory,
    GuildAuthorizationMetrics metrics,
    ILogger<GuildAuthorizationOutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            metrics.RecordWorkerAttempt();
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<GuildAuthorizationOutboxProcessor>();
                if (await processor.ProcessOneAsync(stoppingToken))
                    metrics.RecordPublished();
                else
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                metrics.RecordPublicationError();
                logger.LogError(exception, "Failed to process the guild authorization outbox; retrying.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
