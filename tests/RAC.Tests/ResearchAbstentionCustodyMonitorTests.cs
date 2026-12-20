using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyMonitorTests
{
    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now=new(2026,12,20,0,0,0,TimeSpan.Zero);
        private long stamp;
        public override DateTimeOffset GetUtcNow()=>now;
        public override long TimestampFrequency=>TimeSpan.TicksPerSecond;
        public override long GetTimestamp()=>stamp;
        public void Advance(TimeSpan delta){now+=delta;stamp+=delta.Ticks;}
        public void RollClockBack()=>now-=TimeSpan.FromMinutes(1);
    }

    private sealed class CaptureLogger : ILogger<RacResearchCustodyMonitor>
    {
        public List<(LogLevel Level,string Text)> Entries{get;}=[];
        public IDisposable? BeginScope<TState>(TState state) where TState:notnull=>null;
        public bool IsEnabled(LogLevel level)=>true;
        public void Log<TState>(LogLevel level,EventId eventId,TState state,Exception? exception,Func<TState,Exception?,string> formatter)
            =>Entries.Add((level,formatter(state,exception)));
    }

    [Fact]
    public void Monitor_logs_only_transitions_and_recovers_without_exposing_errors()
    {
        var clock=new ManualClock();
        var logger=new CaptureLogger();
        string state="UNAVAILABLE";
        var monitor=new RacResearchCustodyMonitor(()=>state=="THROW"?throw new IOException("synthetic-secret-path"):new(state),
            ()=>true,clock,logger,TimeSpan.FromSeconds(60));
        Assert.Equal("NOT_OBSERVED",monitor.ReadSnapshot().State);
        monitor.Poll();monitor.Poll();
        Assert.Equal(2,monitor.ReadSnapshot().ConsecutiveFailures);
        Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning,logger.Entries[0].Level);
        state="THROW";monitor.Poll();
        Assert.Single(logger.Entries);
        state="CONSISTENT";monitor.Poll();
        Assert.Equal(0,monitor.ReadSnapshot().ConsecutiveFailures);
        Assert.Equal("CONSISTENT",monitor.ReadSnapshot().State);
        Assert.False(monitor.ReadSnapshot().TradingAuthorized);
        Assert.Equal(2,logger.Entries.Count);
        state="untrusted-path";monitor.Poll();
        Assert.Equal("UNAVAILABLE",monitor.ReadSnapshot().State);
        Assert.All(logger.Entries,e=>{Assert.DoesNotContain("synthetic-secret-path",e.Text);Assert.DoesNotContain("untrusted-path",e.Text);});
    }

    [Fact]
    public void Stale_or_regressed_clock_cannot_report_consistent()
    {
        var clock=new ManualClock();
        var monitor=new RacResearchCustodyMonitor(()=>new("CONSISTENT"),()=>true,clock,
            NullLogger<RacResearchCustodyMonitor>.Instance,TimeSpan.FromSeconds(60));
        monitor.Poll();
        clock.Advance(TimeSpan.FromSeconds(121));
        Assert.Equal("STALE",monitor.ReadSnapshot().State);
        Assert.Equal("STALE",monitor.ReadSnapshot().State);
        monitor.Poll();
        Assert.Equal("CONSISTENT",monitor.ReadSnapshot().State);
        clock.RollClockBack();
        Assert.Equal("STALE",monitor.ReadSnapshot().State);
        Assert.Equal("STALE",monitor.ReadSnapshot().State);
    }

    [Fact]
    public void Disabling_prevents_reads_and_hides_cached_result()
    {
        bool enabled=true;int calls=0;
        var monitor=new RacResearchCustodyMonitor(()=>{calls++;return new("CONSISTENT");},()=>enabled,
            new ManualClock(),NullLogger<RacResearchCustodyMonitor>.Instance,TimeSpan.FromSeconds(60));
        monitor.Poll();
        enabled=false;
        Assert.Equal("DISABLED",monitor.ReadSnapshot().State);
        enabled=true;
        Assert.Equal("NOT_OBSERVED",monitor.ReadSnapshot().State);
        enabled=false;
        monitor.Poll();
        Assert.Equal(1,calls);
        enabled=true;
        Assert.Equal("DISABLED",monitor.ReadSnapshot().State);
        monitor.Poll();
        Assert.Equal("CONSISTENT",monitor.ReadSnapshot().State);
        monitor.MarkStopped();
        Assert.Equal("STOPPED",monitor.ReadSnapshot().State);
    }

    [Fact]
    public void Default_registration_is_off_and_opt_in_requires_status()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection().Build();
        var services=new ServiceCollection();
        services.AddRacResearchCustodyMonitor(config);
        Assert.Empty(services);
        config["ResearchCustody:MonitorEnabled"]="true";
        Assert.Throws<InvalidOperationException>(()=>services.AddRacResearchCustodyMonitor(config));
        config["ResearchCustody:StatusEnabled"]="true";
        config["ResearchCustody:MonitorIntervalSeconds"]="9";
        Assert.Throws<InvalidOperationException>(()=>services.AddRacResearchCustodyMonitor(config));
        config["ResearchCustody:MonitorIntervalSeconds"]="60";
        services.AddLogging();
        services.AddRacResearchCustodyStatus(config);
        services.AddRacResearchCustodyMonitor(config);
        using var provider=services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<RacResearchCustodyMonitor>());
        Assert.IsType<RacResearchCustodyMonitorWorker>(Assert.Single(provider.GetServices<IHostedService>()));
    }

    private sealed class FastClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)
            =>TimeProvider.System.CreateTimer(callback,state,TimeSpan.FromMilliseconds(50),TimeSpan.FromMilliseconds(50));
    }

    [Fact]
    public async Task Worker_polls_repeatedly_recovers_and_stops()
    {
        int calls=0;
        var observed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock=new FastClock();
        var monitor=new RacResearchCustodyMonitor(()=>
        {
            if(Interlocked.Increment(ref calls)==1)throw new IOException("synthetic");
            observed.TrySetResult();
            return new("CONSISTENT");
        },()=>true,clock,NullLogger<RacResearchCustodyMonitor>.Instance,TimeSpan.FromSeconds(60));
        using var worker=new RacResearchCustodyMonitorWorker(monitor,clock);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(timeout.Token);
        try
        {
            await observed.Task.WaitAsync(timeout.Token);
            Assert.True(SpinWait.SpinUntil(()=>monitor.ReadSnapshot().State=="CONSISTENT",TimeSpan.FromSeconds(2)));
        }
        finally{await worker.StopAsync(timeout.Token);}
        Assert.True(Volatile.Read(ref calls)>=2);
        Assert.Equal("STOPPED",monitor.ReadSnapshot().State);
    }
}