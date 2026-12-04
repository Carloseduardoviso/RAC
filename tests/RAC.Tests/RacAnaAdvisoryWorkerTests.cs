using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api;
using RAC.Application;
using Xunit;

namespace RAC.Tests;
public sealed class RacAnaAdvisoryWorkerTests
{
    private sealed class FastClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)
            => TimeProvider.System.CreateTimer(callback,state,TimeSpan.FromMilliseconds(50),TimeSpan.FromMilliseconds(50));
    }

    [Fact]
    public async Task RecoversFromFailureAndCancelsInFlightCycle()
    {
        var calls=0;
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var worker=new RacAnaAdvisoryWorker(async (now,age,ct)=>
        {
            if(Interlocked.Increment(ref calls)==1) throw new InvalidOperationException("Synthetic failure");
            entered.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan,ct); }
            finally { cancelled.TrySetResult(); }
            return RacAnaAdvisory.Summarize([]);
        },NullLogger<RacAnaAdvisoryWorker>.Instance,new FastClock());
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(timeout.Token);
        try { await entered.Task.WaitAsync(timeout.Token); }
        finally { await worker.StopAsync(timeout.Token); }
        await cancelled.Task.WaitAsync(timeout.Token);
        Assert.Equal(2,Volatile.Read(ref calls));
    }

    [Fact]
    public async Task HeartbeatTracksRealAnaCycleAndReportsStop()
    {
        var monitor = new RacAgentHeartbeatMonitor();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var worker = new RacAnaAdvisoryWorker(async (now, age, ct) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return RacAnaAdvisory.Summarize([]);
        }, NullLogger<RacAnaAdvisoryWorker>.Instance, heartbeat: monitor);
        Assert.Equal("NOT_OBSERVED", monitor.Read("ana").Status);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(timeout.Token);
        await entered.Task.WaitAsync(timeout.Token);
        Assert.Equal("RUNNING", monitor.Read("ana").Status);
        release.SetResult();
        Assert.True(SpinWait.SpinUntil(() => monitor.Read("ana").Successes == 1,
            TimeSpan.FromSeconds(5)));
        Assert.Equal("IDLE", monitor.Read("ana").Status);
        Assert.Equal(1, monitor.Read("ana").Successes);
        await worker.StopAsync(timeout.Token);
        Assert.Equal("STOPPED", monitor.Read("ana").Status);
        Assert.False(monitor.Read("ana").TradingAuthorized);
    }

    [Fact]
    public async Task RunsReadOnlyCycleAndStops()
    {
        var observed = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var worker = new RacAnaAdvisoryWorker((now,age,ct) =>
        {
            observed.TrySetResult(age);
            return Task.FromResult(RacAnaAdvisory.Summarize([]));
        },NullLogger<RacAnaAdvisoryWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(timeout.Token);
        try { Assert.Equal(TimeSpan.FromMinutes(15),await observed.Task.WaitAsync(timeout.Token)); }
        finally { await worker.StopAsync(timeout.Token); }
    }
}
