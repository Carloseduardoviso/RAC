using RAC.Infrastructure;

namespace RAC.Api;

public sealed class RafaelCapitalWorker(RafaelTaskExecutor executor, ILogger<RafaelCapitalWorker> logger,
    RacAgentHeartbeatMonitor? heartbeat = null) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        RacSpecialistHeartbeatLoop.RunAsync("rafael", executor.ExecuteNextAsync,
            logger, heartbeat, stoppingToken);
}
