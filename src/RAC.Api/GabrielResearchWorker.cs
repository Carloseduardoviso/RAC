using RAC.Infrastructure;

namespace RAC.Api;

public sealed class GabrielResearchWorker(GabrielTaskExecutor executor, ILogger<GabrielResearchWorker> logger,
    RacAgentHeartbeatMonitor? heartbeat = null) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        RacSpecialistHeartbeatLoop.RunAsync("gabriel", executor.ExecuteNextAsync,
            logger, heartbeat, stoppingToken);
}
