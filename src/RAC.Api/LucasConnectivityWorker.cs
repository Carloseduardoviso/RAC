using RAC.Infrastructure;

namespace RAC.Api;

public sealed class LucasConnectivityWorker(LucasTaskExecutor executor, ILogger<LucasConnectivityWorker> logger,
    RacAgentHeartbeatMonitor? heartbeat = null) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        RacSpecialistHeartbeatLoop.RunAsync("lucas", executor.ExecuteNextAsync,
            logger, heartbeat, stoppingToken);
}
