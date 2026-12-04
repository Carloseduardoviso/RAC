namespace RAC.Api;

// Observe actual executor polling, including an empty queue. Never enable an executor.
internal static class RacSpecialistHeartbeatLoop
{
    internal static async Task RunAsync(string agentId, Func<CancellationToken, Task<bool>> execute,
        ILogger logger, RacAgentHeartbeatMonitor? heartbeat, CancellationToken stoppingToken,
        TimeProvider? clock = null)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30), clock ?? TimeProvider.System);
        var observed = false;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    observed = true;
                    heartbeat?.ReportStarted(agentId);
                    var processed = await execute(stoppingToken);
                    heartbeat?.ReportSucceeded(agentId);
                    if (processed) logger.LogInformation("{AgentId} task processed.", agentId);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    heartbeat?.ReportFailed(agentId, ex);
                    logger.LogWarning("{AgentId} cycle failed: {FailureType}. Pending recovery uses task lease.",
                        agentId, ex.GetType().Name);
                }
                if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally { if (observed) heartbeat?.ReportStopped(agentId); }
    }
}
