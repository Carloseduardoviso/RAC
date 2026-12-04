using RAC.Api;
using Xunit;

namespace RAC.Tests;

public sealed class RacAgentHeartbeatMonitorTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => UtcNow;
        public void Advance(TimeSpan duration) => UtcNow += duration;
    }

    [Fact]
    public void Unobserved_agent_is_never_reported_online()
    {
        var monitor = new RacAgentHeartbeatMonitor(new Clock());
        var view = monitor.Read("ana");
        Assert.Equal("NOT_OBSERVED", view.Status);
        Assert.Null(view.LastSeenUtc);
        Assert.False(view.TradingAuthorized);
    }

    [Fact]
    public void Successful_cycle_expires_without_new_heartbeat()
    {
        var clock = new Clock();
        var monitor = new RacAgentHeartbeatMonitor(clock);
        monitor.ReportStarted("ana");
        Assert.Equal("RUNNING", monitor.Read("ana").Status);
        clock.Advance(TimeSpan.FromSeconds(20));
        monitor.ReportSucceeded("ana");
        Assert.Equal("IDLE", monitor.Read("ana").Status);
        clock.Advance(TimeSpan.FromMinutes(4));
        var stale = monitor.Read("ana");
        Assert.Equal("STALE", stale.Status);
        Assert.Equal(1, stale.Successes);
        Assert.Equal(0, stale.Failures);
        Assert.False(stale.TradingAuthorized);
    }

    [Fact]
    public void Failure_does_not_expose_exception_message_or_authorize_orders()
    {
        var monitor = new RacAgentHeartbeatMonitor(new Clock());
        monitor.ReportFailed("rebeca", new InvalidOperationException("secret data"));
        var snapshot = monitor.Read("rebeca");
        Assert.Equal("FAILED", snapshot.Status);
        Assert.Equal("InvalidOperationException", snapshot.LastFailureType);
        Assert.Equal(1, snapshot.Failures);
        Assert.DoesNotContain("secret data", System.Text.Json.JsonSerializer.Serialize(snapshot));
        Assert.False(snapshot.TradingAuthorized);
    }

    [Fact]
    public void Concurrent_cycles_remain_running_until_last_completion()
    {
        var monitor = new RacAgentHeartbeatMonitor(new Clock());
        monitor.ReportStarted("rebeca");
        monitor.ReportStarted("rebeca");
        monitor.ReportSucceeded("rebeca");
        Assert.Equal("RUNNING", monitor.Read("rebeca").Status);
        Assert.Equal(1, monitor.Read("rebeca").Successes);
        monitor.ReportSucceeded("rebeca");
        Assert.Equal("IDLE", monitor.Read("rebeca").Status);
        Assert.Equal(2, monitor.Read("rebeca").Successes);
    }

    [Fact]
    public void Concurrent_failure_preserves_remaining_running_cycle()
    {
        var monitor = new RacAgentHeartbeatMonitor(new Clock());
        monitor.ReportStarted("carlos");
        monitor.ReportStarted("carlos");
        monitor.ReportFailed("carlos", new InvalidOperationException("do not expose"));
        Assert.Equal("RUNNING", monitor.Read("carlos").Status);
        Assert.Equal(1, monitor.Read("carlos").Failures);
        monitor.ReportSucceeded("carlos");
        var snapshot = monitor.Read("carlos");
        Assert.Equal("IDLE", snapshot.Status);
        Assert.Equal(1, snapshot.Failures);
        Assert.Equal(1, snapshot.Successes);
        Assert.False(snapshot.TradingAuthorized);
    }

    [Fact]
    public void Agent_state_is_isolated_and_stop_is_not_online()
    {
        var monitor = new RacAgentHeartbeatMonitor(new Clock());
        monitor.ReportStarted("ana");
        monitor.ReportStopped("ana");
        Assert.Equal("STOPPED", monitor.Read("ana").Status);
        Assert.Equal("NOT_OBSERVED", monitor.Read("carlos").Status);
        Assert.Throws<ArgumentException>(() => monitor.ReportStarted("Ana Invalid"));
    }
}
