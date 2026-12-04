using RAC.Api;
using Microsoft.Extensions.Logging.Abstractions;
using System.Reflection;

namespace RAC.Tests;

public sealed class RacSpecialistHeartbeatLoopTests
{
    [Fact]
    public async Task Failed_cycle_isolated_then_stops_on_cancellation()
    {
        var monitor = new RacAgentHeartbeatMonitor();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loop = typeof(DanielDiscoveryWorker).Assembly.GetType("RAC.Api.RacSpecialistHeartbeatLoop")!
            .GetMethod("RunAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        Func<CancellationToken, Task<bool>> execute = _ =>
        {
            entered.SetResult();
            throw new InvalidOperationException("secret-internal-message");
        };
        var run = (Task)loop.Invoke(null, ["daniel", execute, NullLogger.Instance, monitor, stop.Token, null])!;
        await entered.Task.WaitAsync(stop.Token);
        while (monitor.Read("daniel").Failures == 0) await Task.Delay(10, stop.Token);
        var failed = monitor.Read("daniel");
        Assert.Equal("FAILED", failed.Status);
        Assert.Equal("InvalidOperationException", failed.LastFailureType);
        Assert.Equal(1, failed.Failures);
        Assert.DoesNotContain("secret-internal-message", System.Text.Json.JsonSerializer.Serialize(failed));
        Assert.Equal("NOT_OBSERVED", monitor.Read("gabriel").Status);
        stop.Cancel();
        await run;
        var stopped = monitor.Read("daniel");
        Assert.Equal("STOPPED", stopped.Status);
        Assert.Equal(1, stopped.Failures);
        Assert.False(stopped.TradingAuthorized);
    }
    [Fact]
    public async Task Failed_cycle_recovers_on_next_tick_without_marking_other_specialists()
    {
        var monitor = new RacAgentHeartbeatMonitor();

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var loop = typeof(DanielDiscoveryWorker).Assembly.GetType("RAC.Api.RacSpecialistHeartbeatLoop")!
            .GetMethod("RunAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        Func<CancellationToken, Task<bool>> execute = _ =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
                throw new InvalidOperationException("private-message");
            recovered.TrySetResult();
            return Task.FromResult(true);
        };
        var run = (Task)loop.Invoke(null, ["daniel", execute, NullLogger.Instance, monitor, stop.Token, null])!;
        while (monitor.Read("daniel").Failures == 0) await Task.Delay(10, stop.Token);
        Assert.Equal("FAILED", monitor.Read("daniel").Status);
        await Task.Delay(TimeSpan.FromSeconds(31), stop.Token);
        await recovered.Task.WaitAsync(stop.Token);
        while (monitor.Read("daniel").Successes == 0) await Task.Delay(10, stop.Token);
        Assert.Equal("IDLE", monitor.Read("daniel").Status);
        Assert.Equal(1, monitor.Read("daniel").Failures);
        Assert.Equal(1, monitor.Read("daniel").Successes);
        Assert.Equal("NOT_OBSERVED", monitor.Read("gabriel").Status);
        stop.Cancel();
        await run;
        Assert.Equal("STOPPED", monitor.Read("daniel").Status);
    }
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
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));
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
