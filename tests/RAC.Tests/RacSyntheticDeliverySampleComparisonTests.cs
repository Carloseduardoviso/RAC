using Comparison = RAC.Application.RacSyntheticDeliverySampleComparison;

namespace RAC.Tests;

public sealed class RacSyntheticDeliverySampleComparisonTests
{
    private static Comparison.Sample Sample(string id, int count, int batchMs, int streamMs)
        => new(id,count,batchMs,streamMs);

    [Fact]
    public void Computes_separate_elapsed_totals_and_weighted_milliseconds_per_record()
    {
        var report = Comparison.Compare([Sample("DEMO-A",10,100,60),Sample("DEMO-B",30,200,100)]);
        Assert.Equal("SYNTHETIC_ONLY", report.Scope);
        Assert.Equal(2, report.SampleCount);
        Assert.Equal(40, report.DeclaredRecordCount);
        Assert.Equal(300, report.BatchElapsedMilliseconds);
        Assert.Equal(160, report.StreamElapsedMilliseconds);
        Assert.Equal(7.5m, report.BatchMillisecondsPerRecord);
        Assert.Equal(4m, report.StreamMillisecondsPerRecord);
    }

    [Fact]
    public void Reports_ties_and_slower_samples_without_selecting_transport()
    {
        var report = Comparison.Compare([Sample("DEMO-A",10,100,100),Sample("DEMO-B",10,100,150)]);
        Assert.Equal(1, report.EqualElapsedSamples);
        Assert.Equal(1, report.StreamLongerSamples);
        Assert.Equal(0, report.BatchLongerSamples);
    }

    [Fact]
    public void Input_order_does_not_change_totals()
    {
        var a = Sample("DEMO-A",5,15,5);
        var b = Sample("DEMO-B",5,10,20);
        Assert.Equal(Comparison.Compare([a,b]), Comparison.Compare([b,a]));
    }

    [Fact]
    public void Rejects_invalid_durations_record_counts_and_duplicate_samples()
    {
        var a = Sample("DEMO-A",10,100,100);
        Assert.Throws<ArgumentException>(() => Comparison.Compare([a,a]));
        Assert.Throws<ArgumentException>(() => Comparison.Compare([a with { RecordCount=0 }]));
        Assert.Throws<ArgumentException>(() => Comparison.Compare([a with { BatchElapsedMilliseconds=0 }]));
        Assert.Throws<ArgumentException>(() => Comparison.Compare([a with { StreamElapsedMilliseconds=-1 }]));
        Assert.Throws<ArgumentException>(() => Comparison.Compare([a with { SampleId="REAL-SAMPLE" }]));
    }

    [Fact]
    public void Rejects_empty_or_excessive_population()
    {
        Assert.Throws<ArgumentException>(() => Comparison.Compare([]));
        Assert.Throws<ArgumentException>(() => Comparison.Compare(Enumerable.Range(1,101)
            .Select(i=>Sample("DEMO-"+i,1,1,1)).ToArray()));
        Assert.Throws<ArgumentException>(() => Comparison.Compare([Sample("DEMO-A",1000001,1,1)]));
    }
}
