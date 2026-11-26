using Microsoft.EntityFrameworkCore;
using Okidoki.Infrastructure.Data;
using Okidoki.Redis;

namespace Okidoki.Api.Initialization;

public sealed class GuildAuthorizationOutboxMonitor(
    AppDbContext context,
    GuildAuthorizationMetrics metrics)
{
    public async Task SampleAsync(CancellationToken cancellationToken = default)
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = """
                SELECT COUNT_BIG(*), MIN([CreatedAtUtc]), SYSUTCDATETIME()
                FROM [GuildAuthorizationOutbox];
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            var pending = reader.GetInt64(0);
            var oldestAgeSeconds = pending == 0
                ? 0
                : Math.Max(0, (reader.GetDateTime(2) - reader.GetDateTime(1)).TotalSeconds);
            metrics.RecordOutboxSample(pending, oldestAgeSeconds);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }
}

public sealed class GuildAuthorizationOutboxMonitorWorker(
    IServiceScopeFactory scopeFactory,
    GuildAuthorizationMetrics metrics,
    ILogger<GuildAuthorizationOutboxMonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<GuildAuthorizationOutboxMonitor>()
                    .SampleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                metrics.RecordSamplingError();
                logger.LogError(exception, "Failed to sample the guild authorization outbox.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
