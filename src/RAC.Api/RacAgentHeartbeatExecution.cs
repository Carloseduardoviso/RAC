namespace RAC.Api;

// One observation per actual invoked advisory, never a periodic synthetic heartbeat.
// The monitor records only lifecycle metadata; no private evidence or credentials.
public static class RacAgentHeartbeatExecution
{
    public static async Task<T> RunAsync<T>(RacAgentHeartbeatMonitor monitor, string agentId,
        Func<Task<T>> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        monitor.ReportStarted(agentId);
        try
        {
            var result = await action();
            monitor.ReportSucceeded(agentId);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            monitor.ReportCancelled(agentId);
            throw;
        }
        catch (Exception error)
        {
            monitor.ReportFailed(agentId, error);
            throw;
        }
    }
}
