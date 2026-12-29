using RAC.Application;
using static RAC.Application.RacMacroVintageSnapshot;
using static RAC.Application.RacSyntheticEconomicCycleComparison;
namespace RAC.Tests;

public sealed class RacSyntheticEconomicCycleComparisonTests
{
    private static readonly Series Key=new("demo-activity","demo-region","ACTIVITY","INDEX","MONTHLY","NSA","demo-source");
    private static readonly Cycle First=new("demo-first",new(2025,1,1),3);
    private static readonly Cycle Second=new("demo-second",new(2026,1,1),3);
    private static readonly DateTimeOffset AsOf=new(2026,5,1,0,0,0,TimeSpan.Zero);

    private static Vintage Row(DateOnly start,decimal value)=>new(Key,start,1,value,
        new DateTimeOffset(start.AddMonths(1).ToDateTime(TimeOnly.MinValue),TimeSpan.Zero),
        new DateTimeOffset(start.AddMonths(1).ToDateTime(TimeOnly.MinValue),TimeSpan.Zero).AddDays(1),new string('A',64));
    private static Vintage[] Rows()=>[
        Row(First.StartPeriod,100m),Row(First.StartPeriod.AddMonths(1),90m),Row(First.StartPeriod.AddMonths(2),110m),
        Row(Second.StartPeriod,100m),Row(Second.StartPeriod.AddMonths(1),120m),Row(Second.StartPeriod.AddMonths(2),95m)];
    private static Report Run(Vintage[] rows)=>Compare("SYNTHETIC_ONLY",Key,First,Second,rows,AsOf);

    [Fact]
    public void Same_indicator_cycles_show_distinct_observed_changes_not_predictions()
    {
        var r=Run(Rows());
        Assert.Equal("DECLARED_CYCLE_COMPARISON_ONLY",r.Status);
        Assert.Equal(3,r.Earlier!.SampleSize);
        Assert.Equal(100m,r.Earlier.StartValue);
        Assert.Equal(110m,r.Earlier.EndValue);
        Assert.Equal(10m,r.Earlier.Change);
        Assert.Equal(90m,r.Earlier.Minimum);
        Assert.Equal(110m,r.Earlier.Maximum);
        Assert.Equal(100m,r.Earlier.Mean);
        Assert.Equal(-5m,r.Later!.Change);
        Assert.Equal(-15m,r.ChangeDifference);
        Assert.False(r.PredictionProvided);
        Assert.False(r.RecurrenceAssumed);
        Assert.False(r.IndependentDataVerified);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void Missing_or_conflicting_periods_withhold_both_summaries()
    {
        var rows=Rows();
        var missing=Run(rows[..^1]);
        Assert.Equal("EVIDENCE_INCOMPLETE",missing.Status);
        Assert.Null(missing.Earlier);Assert.Null(missing.Later);Assert.Null(missing.ChangeDifference);
        var conflict=Run([..rows,rows[0] with{Value=999m}]);
        Assert.Null(conflict.Earlier);Assert.Null(conflict.Later);
        Assert.Contains(conflict.Findings,x=>x.Contains("CONFLICTING_REVISION"));
    }

    [Fact]
    public void Future_revision_is_excluded_from_historical_digest_and_values()
    {
        var rows=Rows();var prior=Run(rows);
        var future=rows[0] with{Revision=2,Value=999m,PublishedUtc=AsOf.AddDays(1),AvailableUtc=AsOf.AddDays(2)};
        var extended=Run([..rows,future]);
        Assert.Equal(prior.EvidenceSha256,extended.EvidenceSha256);
        Assert.Equal(prior.Earlier,extended.Earlier);
        var seen=Compare("SYNTHETIC_ONLY",Key,First,Second,[..rows,future],AsOf.AddDays(3));
        Assert.NotEqual(prior.EvidenceSha256,seen.EvidenceSha256);
        Assert.Equal(999m,seen.Earlier!.StartValue);
    }

    [Fact]
    public void Reordered_rows_and_cycle_arguments_preserve_chronological_digest()
    {
        var rows=Rows();var a=Run(rows);
        var b=Compare("SYNTHETIC_ONLY",Key,Second,First,rows.Reverse().ToArray(),AsOf);
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.Equal(a.Earlier,b.Earlier);
    }

    [Fact]
    public void Unequal_overlapping_or_nonfictional_cycles_and_live_mode_are_rejected()
    {
        var rows=Rows();
        Assert.Throws<ArgumentException>(()=>Compare("LIVE",Key,First,Second,rows,AsOf));
        Assert.Throws<ArgumentException>(()=>Compare("SYNTHETIC_ONLY",Key,First,Second with{PeriodCount=4},rows,AsOf));
        Assert.Throws<ArgumentException>(()=>Compare("SYNTHETIC_ONLY",Key,First,Second with{StartPeriod=First.StartPeriod.AddMonths(1)},rows,AsOf));
        Assert.Throws<ArgumentException>(()=>Compare("SYNTHETIC_ONLY",Key with{Id="actual"},First,Second,rows,AsOf));
        Assert.Throws<ArgumentException>(()=>Compare("SYNTHETIC_ONLY",Key,First,Second with{Id=First.Id},rows,AsOf));
    }
}
