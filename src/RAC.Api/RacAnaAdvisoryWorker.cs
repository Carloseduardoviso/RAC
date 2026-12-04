using RAC.Application;

namespace RAC.Api;

// Not registered by default. Advisory-only cycle; no order or risk-state dependency.
public sealed class RacAnaAdvisoryWorker(
    Func<DateTimeOffset,TimeSpan,CancellationToken,Task<RacAnaAdvisoryResult>> review,
    ILogger<RacAnaAdvisoryWorker> logger,
    TimeProvider? timeProvider = null,
    RacAgentHeartbeatMonitor? heartbeat = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var clock = timeProvider ?? TimeProvider.System;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        try
        {
            do
            {
                try
                {
                    heartbeat?.ReportStarted("ana");
                    var result = await review(clock.GetUtcNow(),TimeSpan.FromMinutes(15),stoppingToken);
                    heartbeat?.ReportSucceeded("ana");
                    logger.LogInformation("Ana advisory: {Status}; evidence count {Count}.",
                        result.Status,result.EvidenceIds.Count);
                }
                catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { return; }
                catch(Exception ex)
                {
                    heartbeat?.ReportFailed("ana",ex);
                    logger.LogWarning("Ana advisory unavailable: {FailureType}.",ex.GetType().Name);
                }
            } while(await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { }
        finally { heartbeat?.ReportStopped("ana"); }
    }
}
