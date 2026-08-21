using Microsoft.AspNetCore.SignalR;
using YoloSafe.Server.Hubs;

namespace YoloSafe.Server.Services;

public sealed class MonitoringBroadcastService(
    IHubContext<MonitoringHub> hub,
    SituationService situation,
    ILogger<MonitoringBroadcastService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var snapshot = await situation.GetSnapshotAsync(stoppingToken);
                await hub.Clients.All.SendAsync("SituationUpdated", snapshot, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Unable to broadcast the latest monitoring snapshot.");
            }
        }
    }
}
