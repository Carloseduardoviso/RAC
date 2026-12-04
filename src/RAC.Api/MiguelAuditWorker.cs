using RAC.Infrastructure;

namespace RAC.Api;

public sealed class MiguelAuditWorker(MiguelTaskExecutor executor, ILogger<MiguelAuditWorker> logger,
    RacAgentHeartbeatMonitor? heartbeat = null) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        RacSpecialistHeartbeatLoop.RunAsync("miguel", executor.ExecuteNextAsync,
            logger, heartbeat, stoppingToken);
}
