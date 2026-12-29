using Review = RAC.Application.RacSyntheticCrisisIntervalSummary;

namespace RAC.Tests;

public sealed class RacSyntheticCrisisIntervalSummaryTests
{
    private static Review.Interval Item(string id,int start,int end,int target) => new(id,start,end,target);

    [Fact]
    public void Separates_union_overlap_and_declared_recovery_target()
    {
        var r=Review.Summarize([Item("DEMO-A",0,10,12),Item("DEMO-B",5,15,8),Item("DEMO-C",20,25,5)]);
        Assert.Equal("SYNTHETIC_ONLY",r.Scope);
        Assert.Equal(3,r.EventCount);
        Assert.Equal(20,r.AnyUnavailableSeconds);
        Assert.Equal(5,r.ConcurrentEventSeconds);
        Assert.Equal(2,r.MaximumConcurrentEvents);
        Assert.Equal(1,r.DeclaredTargetExceedances);
    }

    [Fact]
    public void Adjacent_intervals_are_not_simultaneous()
    {
        var r=Review.Summarize([Item("DEMO-A",0,10,10),Item("DEMO-B",10,20,10)]);
        Assert.Equal(20,r.AnyUnavailableSeconds);
        Assert.Equal(0,r.ConcurrentEventSeconds);
        Assert.Equal(1,r.MaximumConcurrentEvents);
        Assert.Equal(0,r.DeclaredTargetExceedances);
    }

    [Fact]
    public void Nested_intervals_measure_duration_not_pairwise_sum()
    {
        var a=Item("DEMO-A",0,20,20);
        var b=Item("DEMO-B",5,15,10);
        var c=Item("DEMO-C",10,12,2);
        var r=Review.Summarize([a,b,c]);
        Assert.Equal(20,r.AnyUnavailableSeconds);
        Assert.Equal(10,r.ConcurrentEventSeconds);
        Assert.Equal(3,r.MaximumConcurrentEvents);
        Assert.Equal(r,Review.Summarize([c,a,b]));
    }

    [Fact]
    public void Empty_population_is_explicitly_zero()
    {
        var r=Review.Summarize([]);
        Assert.Equal(0,r.EventCount);
        Assert.Equal(0,r.AnyUnavailableSeconds);
        Assert.Equal(0,r.MaximumConcurrentEvents);
    }

    [Fact]
    public void Rejects_invalid_window_duplicate_id_and_nonfictional_labels()
    {
        var a=Item("DEMO-A",5,10,10);
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a,a]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a with { StartSecond=-1 }]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a with { EndSecond=5 }]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a with { TargetSeconds=0 }]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a with { EventId="REAL" }]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a with { EndSecond=86401 }]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize(Enumerable.Range(0,101)
            .Select(i=>Item("DEMO-"+i,0,1,1)).ToArray()));
    }
}
