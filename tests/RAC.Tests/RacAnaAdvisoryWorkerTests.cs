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
