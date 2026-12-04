using RAC.Api;
using Microsoft.Extensions.Logging.Abstractions;
using System.Reflection;

namespace RAC.Tests;

public sealed class RacSpecialistHeartbeatLoopTests
{
    [Theory]
    [InlineData("daniel")]
    [InlineData("gabriel")]
    [InlineData("rafael")]
    [InlineData("samuel")]
    [InlineData("miguel")]
    [InlineData("lucas")]
    public async Task ObservesEmptyQueueAndStops(string id)
    {
        var monitor = new RacAgentHeartbeatMonitor();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loop = typeof(DanielDiscoveryWorker).Assembly.GetType("RAC.Api.RacSpecialistHeartbeatLoop")!
            .GetMethod("RunAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        Func<CancellationToken,Task<bool>> execute = async ct =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(ct);
            return false;
        };
        var run = (Task)loop.Invoke(null, [id, execute, NullLogger.Instance, monitor, stop.Token, null])!;
        await entered.Task.WaitAsync(stop.Token);
        Assert.Equal("RUNNING", monitor.Read(id).Status);
        Assert.Equal("NOT_OBSERVED", monitor.Read("ana").Status);
        release.SetResult();
        while (monitor.Read(id).Successes == 0) await Task.Delay(10, stop.Token);
        Assert.Equal("IDLE", monitor.Read(id).Status);
        stop.Cancel();
        await run;
        Assert.Equal("STOPPED", monitor.Read(id).Status);
        Assert.False(monitor.Read(id).TradingAuthorized);
    }
}
