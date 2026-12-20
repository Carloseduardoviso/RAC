using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyHistoryTests : IDisposable
{
    private readonly string dir=Path.Combine(Path.GetTempPath(),"rac-custody-monitor-history-"+Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now=new(2026,12,20,0,0,0,TimeSpan.Zero);
    private string FilePath=>Path.Combine(dir,"custody-monitor-history.json");
    public ResearchAbstentionCustodyHistoryTests()=>Directory.CreateDirectory(dir);
    public void Dispose()=>Directory.Delete(dir,true);

    [Fact]
    public void History_survives_restart_and_deduplicates_transitions()
    {
        var first=new RacResearchCustodyHistory(dir);
        Assert.Empty(first.Read(20).Events);
        Assert.True(first.Record("UNAVAILABLE",Now));
        var restarted=new RacResearchCustodyHistory(dir);
        Assert.False(restarted.Record("UNAVAILABLE",Now.AddSeconds(1)));
        Assert.True(restarted.Record("CONSISTENT",Now.AddSeconds(2)));
        var page=first.Read(1);
        Assert.Equal(2,page.Retained);
        Assert.Equal(0,page.Dropped);
        Assert.Equal("CONSISTENT",Assert.Single(page.Events).State);
        Assert.Equal(2,page.Events[0].Sequence);
        Assert.False(page.TradingAuthorized);
    }

    [Fact]
    public void History_retention_is_bounded_and_sequences_continue()
    {
        var history=new RacResearchCustodyHistory(dir);
        for(int i=0;i<RacResearchCustodyHistory.Capacity+3;i++)
            Assert.True(history.Record(i%2==0?"UNAVAILABLE":"CONSISTENT",Now.AddSeconds(i)));
        var page=history.Read(100);
        Assert.Equal(RacResearchCustodyHistory.Capacity,page.Retained);
        Assert.Equal(3,page.Dropped);
        Assert.Equal(RacResearchCustodyHistory.Capacity+3,page.Events[0].Sequence);
        Assert.Equal(100,page.Events.Length);
        Assert.Empty(Directory.GetFiles(dir,"*.partial"));
    }

    [Fact]
    public void History_does_not_overwrite_corruption_or_regressed_clock()
    {
        var history=new RacResearchCustodyHistory(dir);
        history.Record("UNAVAILABLE",Now);
        var original=File.ReadAllBytes(FilePath);
        Assert.Throws<InvalidDataException>(()=>history.Record("CONSISTENT",Now.AddSeconds(-1)));
        Assert.Equal(original,File.ReadAllBytes(FilePath));
        File.WriteAllText(FilePath,"{}");
        Assert.Throws<InvalidDataException>(()=>history.Record("CONSISTENT",Now));
        Assert.Equal("{}",File.ReadAllText(FilePath));
        Assert.Throws<InvalidDataException>(()=>history.Read(20));
    }

    [Fact]
    public void Invalid_states_and_limits_are_rejected()
    {
        var history=new RacResearchCustodyHistory(dir);
        Assert.Throws<ArgumentException>(()=>history.Record("secret-path",Now));
        Assert.Throws<ArgumentOutOfRangeException>(()=>history.Read(0));
        Assert.Throws<ArgumentOutOfRangeException>(()=>history.Read(101));
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Monitor_retries_failed_history_and_does_not_report_consistent()
    {
        var history=new RacResearchCustodyHistory(dir);
        File.WriteAllText(FilePath,"{}");
        var monitor=new RacResearchCustodyMonitor(()=>new("CONSISTENT"),()=>true,TimeProvider.System,
            NullLogger<RacResearchCustodyMonitor>.Instance,TimeSpan.FromSeconds(60),history);
        monitor.Poll();
        Assert.Equal("HISTORY_UNAVAILABLE",monitor.ReadSnapshot().State);
        Assert.False(monitor.ReadSnapshot().TradingAuthorized);
        Assert.Equal("{}",File.ReadAllText(FilePath));
        File.Delete(FilePath); // isolated test simulates manual replacement after investigation
        monitor.Poll();
        Assert.Equal("CONSISTENT",monitor.ReadSnapshot().State);
        monitor.Poll();
        Assert.Single(history.Read(20).Events);
    }

    [Fact]
    public void History_is_opt_in_and_requires_absolute_directory_and_monitor()
    {
        var cfg=new ConfigurationBuilder().AddInMemoryCollection().Build();
        var services=new ServiceCollection();
        cfg["ResearchCustody:HistoryEnabled"]="true";
        Assert.Throws<InvalidOperationException>(()=>services.AddRacResearchCustodyMonitor(cfg));
        cfg["ResearchCustody:MonitorEnabled"]="true";
        cfg["ResearchCustody:StatusEnabled"]="true";
        cfg["ResearchCustody:HistoryDirectory"]="relative";
        Assert.Throws<InvalidOperationException>(()=>services.AddRacResearchCustodyMonitor(cfg));
        cfg["ResearchCustody:HistoryDirectory"]=dir;
        services.AddLogging();
        services.AddRacResearchCustodyStatus(cfg);
        services.AddRacResearchCustodyMonitor(cfg);
        using var provider=services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<RacResearchCustodyHistory>());
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Monitor_does_not_write_history_while_disabled()
    {
        var history=new RacResearchCustodyHistory(dir);
        var monitor=new RacResearchCustodyMonitor(()=>throw new InvalidOperationException(),()=>false,TimeProvider.System,
            NullLogger<RacResearchCustodyMonitor>.Instance,TimeSpan.FromSeconds(60),history);
        monitor.Poll();
        Assert.Equal("DISABLED",monitor.ReadSnapshot().State);
        Assert.False(File.Exists(FilePath));
    }
}