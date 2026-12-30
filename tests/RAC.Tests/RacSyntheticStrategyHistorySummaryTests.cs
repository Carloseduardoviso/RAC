using History = RAC.Application.RacSyntheticStrategyHistorySummary;

namespace RAC.Tests;

public sealed class RacSyntheticStrategyHistorySummaryTests
{
    private static readonly DateOnly Day = new(2026,12,1);
    private static History.Entry Item(string id,int version,string label,string? archive=null)
        => new(id,version,Day.AddDays(version),label,archive);

    [Fact]
    public void Counts_separate_fictional_historical_series_without_applying_any_state()
    {
        var r=History.Summarize([Item("DEMO-A",1,"RESEARCH"),Item("DEMO-A",2,"TRAINING"),
            Item("DEMO-B",1,"RESEARCH")]);
        Assert.Equal("SYNTHETIC_ONLY",r.Scope);
        Assert.Equal(2,r.SeriesCount);
        Assert.Equal(3,r.EntryCount);
        Assert.False(r.StateChanged);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void Rejects_missing_versions_duplicates_and_regressive_record_dates()
    {
        var a=Item("DEMO-A",1,"RESEARCH");
        Assert.Throws<ArgumentException>(()=>History.Summarize([a,a]));
        Assert.Throws<ArgumentException>(()=>History.Summarize([a,Item("DEMO-A",3,"TRAINING")]));
        Assert.Throws<ArgumentException>(()=>History.Summarize([a,Item("DEMO-A",2,"TRAINING") with{RecordedOn=Day}]));
    }

    [Fact]
    public void Includes_all_eight_documentary_labels_and_explicit_empty_counts()
    {
        var r=History.Summarize([Item("DEMO-A",1,"SUSPENDED")]);
        Assert.Equal(new[]{"RESEARCH","TRAINING","HOMOLOGATION_DECLARED","ACTIVATION_DECLARED","MONITORING","SUSPENDED","RECOVERY","RETIRED"},
            r.StateCounts.Select(x=>x.Label));
        Assert.Equal(1,r.StateCounts.Single(x=>x.Label=="SUSPENDED").Count);
        Assert.Equal(0,r.StateCounts.Single(x=>x.Label=="ACTIVATION_DECLARED").Count);
    }

    [Fact]
    public void Retirement_archive_labels_are_only_declared_metadata()
    {
        var r=History.Summarize([Item("DEMO-A",1,"RETIRED","DEMO-ARCHIVE-A"),Item("DEMO-B",1,"RETIRED")]);
        Assert.Equal(1,r.RetiredEntriesWithArchiveReference);
        Assert.Equal(1,r.RetiredEntriesWithoutArchiveReference);
        Assert.False(r.StateChanged);
        Assert.False(r.ArchiveVerified);
    }

    [Fact]
    public void Rejects_nonfictional_scope_unknown_label_and_oversize_population()
    {
        var a=Item("DEMO-A",1,"RESEARCH");
        Assert.Throws<ArgumentException>(()=>History.Summarize([a with{SeriesId="REAL"}]));
        Assert.Throws<ArgumentException>(()=>History.Summarize([a with{Label="BUY"}]));
        Assert.Throws<ArgumentException>(()=>History.Summarize([a with{ArchiveReference="REAL"}]));
        Assert.Throws<ArgumentException>(()=>History.Summarize(Enumerable.Range(0,101)
            .Select(i=>Item("DEMO-"+i,1,"RESEARCH")).ToArray()));
    }
}
