using Okidoki.App.Contracts;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.Redis;

namespace Okidoki.Api.Hubs;

public sealed class RedisPresenceWorker(
    RedisUserPresence presence,
    IServiceScopeFactory scopeFactory,
    ILogger<RedisPresenceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var heartbeat = Task.Delay(presence.HeartbeatInterval, stoppingToken);
        var sweep = Task.Delay(presence.SweepInterval, stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var completed = await Task.WhenAny(heartbeat, sweep);
            if (completed == heartbeat)
            {
                try
                {
                    await presence.RefreshLeasesAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Failed to refresh Redis presence leases.");
                }
                heartbeat = Task.Delay(presence.HeartbeatInterval, stoppingToken);
                continue;
            }

            try
            {
                var offlineUsers = await presence.SweepExpiredAsync(stoppingToken);
                if (offlineUsers.Count > 0)
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var notifier = scope.ServiceProvider.GetRequiredService<IRealTimeNotifier>();
                    foreach (var userId in offlineUsers)
                    {
                        await notifier.UserOnlineStateChangedAsync(
                            userId,
                            UserOnlineState.Offline,
                            stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to sweep expired Redis presence leases.");
            }
            sweep = Task.Delay(presence.SweepInterval, stoppingToken);
        }
    }
}
