using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Okidoki.App.Configuration;
using Okidoki.Infrastructure.Audit;

namespace Okidoki.Audit.Publisher;

public sealed class AuditOutboxWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<AuditPublisherOptions> options,
    AuditPublisherMetrics metrics,
    ILogger<AuditOutboxWorker> logger,
    TimeProvider timeProvider
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var consecutiveErrors = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            metrics.RecordAttempt();
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<AuditOutboxProcessor>();
                metrics.RecordBacklog(await processor.GetBacklogAsync(stoppingToken));
                if (await processor.ProcessOneAsync(stoppingToken))
                {
                    metrics.RecordPublished();
                    consecutiveErrors = 0;
                    continue;
                }

                await Task.Delay(
                    TimeSpan.FromSeconds(options.Value.IdleDelaySeconds),
                    timeProvider,
                    stoppingToken
                );
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                metrics.RecordError();
                logger.LogError(exception, "Failed to publish an audit outbox batch; retrying.");
                consecutiveErrors++;
                var delaySeconds = Math.Min(
                    60,
                    5 * Math.Pow(2, Math.Min(consecutiveErrors - 1, 4))
                );
                await Task.Delay(
                    TimeSpan.FromSeconds(delaySeconds + Random.Shared.NextDouble()),
                    timeProvider,
                    stoppingToken
                );
            }
        }
    }
}
