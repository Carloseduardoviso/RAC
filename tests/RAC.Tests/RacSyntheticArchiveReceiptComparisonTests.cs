using Comparison = RAC.Application.RacSyntheticArchiveReceiptComparison;

namespace RAC.Tests;

public sealed class RacSyntheticArchiveReceiptComparisonTests
{
    private static Comparison.Entry Item(string id,char digest='A',string source="DEMO-SOURCE")
        =>new(id,source,new string(digest,64));

    [Fact]
    public void Same_declared_receipts_and_provenance_are_counted_as_matching()
    {
        var a=Item("DEMO-A");
        var b=Item("DEMO-B",'B');
        var report=Comparison.Compare([a,b],[b,a]);
        Assert.Equal("SYNTHETIC_ONLY",report.Scope);
        Assert.Equal(2,report.ExpectedCount);
        Assert.Equal(2,report.MatchingCount);
        Assert.Equal(0,report.MissingCount);
        Assert.Equal(0,report.ChangedCount);
        Assert.Equal(0,report.AddedCount);
    }

    [Fact]
    public void Missing_changed_and_added_receipts_are_separate()
    {
        var a=Item("DEMO-A");
        var b=Item("DEMO-B");
        var c=Item("DEMO-C");
        var report=Comparison.Compare([a,b,c],[a,b with{DeclaredSha256=new string('B',64)},Item("DEMO-D")]);
        Assert.Equal(1,report.MatchingCount);
        Assert.Equal(1,report.MissingCount);
        Assert.Equal(1,report.ChangedCount);
        Assert.Equal(1,report.AddedCount);
    }

    [Fact]
    public void Changed_declared_source_is_not_matching_even_if_digest_equal()
    {
        var a=Item("DEMO-A");
        var report=Comparison.Compare([a],[a with{SourceId="DEMO-OTHER"}]);
        Assert.Equal(0,report.MatchingCount);
        Assert.Equal(1,report.ChangedCount);
    }

    [Fact]
    public void Empty_population_remains_explicit()
    {
        var report=Comparison.Compare([],[]);
        Assert.Equal(0,report.ExpectedCount);
        Assert.Equal(0,report.MatchingCount);
        Assert.Equal(1,Comparison.Compare([],[Item("DEMO-A")]).AddedCount);
    }

    [Fact]
    public void Rejects_duplicates_nonfictional_labels_invalid_digests_and_excess()
    {
        var a=Item("DEMO-A");
        Assert.Throws<ArgumentException>(()=>Comparison.Compare([a,a],[]));
        Assert.Throws<ArgumentException>(()=>Comparison.Compare([],[a,a]));
        Assert.Throws<ArgumentException>(()=>Comparison.Compare([a with{SourceId="REAL-SOURCE"}],[]));
        Assert.Throws<ArgumentException>(()=>Comparison.Compare([a with{DocumentId="REAL-DOC"}],[]));
        Assert.Throws<ArgumentException>(()=>Comparison.Compare([a with{DeclaredSha256="invalid"}],[]));
        Assert.Throws<ArgumentException>(()=>Comparison.Compare(Enumerable.Range(0,101)
            .Select(i=>Item("DEMO-"+i)).ToArray(),[]));
    }
}
