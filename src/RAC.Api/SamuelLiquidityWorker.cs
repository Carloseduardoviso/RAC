using RAC.Infrastructure;

namespace RAC.Api;

public sealed class SamuelLiquidityWorker(SamuelTaskExecutor executor, ILogger<SamuelLiquidityWorker> logger,
    RacAgentHeartbeatMonitor? heartbeat = null) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        RacSpecialistHeartbeatLoop.RunAsync("samuel", executor.ExecuteNextAsync,
            logger, heartbeat, stoppingToken);
}
