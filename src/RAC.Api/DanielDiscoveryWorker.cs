using RAC.Infrastructure;

namespace RAC.Api;

public sealed class DanielDiscoveryWorker(DanielTaskExecutor executor, ILogger<DanielDiscoveryWorker> logger,
    RacAgentHeartbeatMonitor? heartbeat = null) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        RacSpecialistHeartbeatLoop.RunAsync("daniel", executor.ExecuteNextAsync,
            logger, heartbeat, stoppingToken);
}
