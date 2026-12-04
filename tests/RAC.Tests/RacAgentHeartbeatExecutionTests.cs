using RAC.Api;
using Xunit;

namespace RAC.Tests;

public sealed class RacAgentHeartbeatExecutionTests
{
    [Theory]
    [InlineData("rebeca")]
    [InlineData("carlos")]
    public async Task Success_is_observed_only_while_real_action_runs(string agent)
    {
        var monitor = new RacAgentHeartbeatMonitor();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.Equal("NOT_OBSERVED", monitor.Read(agent).Status);
        var run = RacAgentHeartbeatExecution.RunAsync(monitor, agent, async () =>
        {
            await gate.Task;
            return 42;
        }, CancellationToken.None);
        Assert.Equal("RUNNING", monitor.Read(agent).Status);
        Assert.Equal("NOT_OBSERVED", monitor.Read("ana").Status);
        gate.SetResult();
        Assert.Equal(42, await run);
        var snapshot = monitor.Read(agent);
        Assert.Equal("IDLE", snapshot.Status);
        Assert.Equal(1, snapshot.Successes);
        Assert.False(snapshot.TradingAuthorized);
    }

    [Theory]
    [InlineData("rebeca")]
    [InlineData("carlos")]
    public async Task Failure_is_observed_without_message_contents(string agent)
    {
        var monitor = new RacAgentHeartbeatMonitor();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RacAgentHeartbeatExecution.RunAsync<int>(monitor, agent,
                () => throw new InvalidOperationException("private financial evidence"),
                CancellationToken.None));
        var view = monitor.Read(agent);
        Assert.Equal("FAILED", view.Status);
        Assert.Equal(1, view.Failures);
        Assert.Equal("InvalidOperationException", view.LastFailureType);
        Assert.DoesNotContain("private financial evidence",
            System.Text.Json.JsonSerializer.Serialize(view));
        Assert.False(view.TradingAuthorized);
    }

    [Fact]
    public async Task Cancelled_execution_does_not_report_false_failure()
    {
        var monitor = new RacAgentHeartbeatMonitor();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RacAgentHeartbeatExecution.RunAsync(monitor, "rebeca",
                () => Task.FromResult(1), cancelled.Token));
        Assert.Equal("NOT_OBSERVED", monitor.Read("rebeca").Status);
        using var during = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RacAgentHeartbeatExecution.RunAsync<int>(monitor, "carlos",
                () => { during.Cancel(); throw new OperationCanceledException(during.Token); },
                during.Token));
        Assert.Equal("STOPPED", monitor.Read("carlos").Status);
        Assert.Equal(0, monitor.Read("carlos").Failures);
    }

    [Fact]
    public async Task Cancelling_one_execution_preserves_other_running_execution()
    {
        var monitor = new RacAgentHeartbeatMonitor();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = RacAgentHeartbeatExecution.RunAsync(monitor, "rebeca", async () =>
        {
            await gate.Task;
            return 42;
        }, CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RacAgentHeartbeatExecution.RunAsync<int>(monitor, "rebeca",
                () => { cancellation.Cancel(); throw new OperationCanceledException(cancellation.Token); },
                cancellation.Token));
        Assert.Equal("RUNNING", monitor.Read("rebeca").Status);
        Assert.Equal(0, monitor.Read("rebeca").Failures);
        gate.SetResult();
        Assert.Equal(42, await run);
        Assert.Equal("IDLE", monitor.Read("rebeca").Status);
        Assert.Equal(1, monitor.Read("rebeca").Successes);
    }
}
