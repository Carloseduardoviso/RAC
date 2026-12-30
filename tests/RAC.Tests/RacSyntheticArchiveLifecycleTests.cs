using RAC.Application;
using static RAC.Application.RacSyntheticArchiveLifecycle;
using Category = RAC.Application.RacSyntheticRetentionCalendar.Category;

namespace RAC.Tests;
public sealed class RacSyntheticArchiveLifecycleTests
{
    private static readonly DateOnly AsOf = new(2026,1,31);
    private static readonly Entry A = new("DEMO-A","HISTORICAL",100,Category.General,new(2026,1,1),30,false);
    private static readonly Entry B = new("DEMO-B","HISTORICAL",200,Category.Audit,new(2026,1,1),30,false);
    private static readonly Entry C = new("DEMO-C","QUARANTINE",50,Category.General,new(2026,1,2),null,false);
    private static Report Run(params Entry[] entries) => Review(AsOf, entries);

    [Fact]
    public void Reconciles_counts_and_bytes_by_archive_category()
    {
        var r = Run(A,B,C);
        Assert.Equal(3,r.TotalCount);
        Assert.Equal(350,r.TotalDeclaredBytes);
        var history = Assert.Single(r.Categories,x => x.Category == "HISTORICAL");
        Assert.Equal(2,history.Count);
        Assert.Equal(300,history.DeclaredBytes);
        Assert.Equal(1,history.Due);
        Assert.Equal(1,history.Protected);
        Assert.Equal(8,r.Categories.Count);
    }

    [Fact]
    public void Unknown_intervals_and_future_reviews_are_separate()
    {
        var r = Run(C,A with { ReviewAfterDays = 60 });
        Assert.Equal(1,r.Categories.Sum(x => x.Unknown));
        Assert.Equal(1,r.Categories.Sum(x => x.NotDue));
        Assert.Equal(0,r.Categories.Sum(x => x.Due));
    }

    [Fact]
    public void Holds_are_not_counted_as_due_even_in_obsolete_archive()
    {
        var r = Run(A with { ArchiveCategory = "OBSOLETE", DeclaredHold = true });
        var group = Assert.Single(r.Categories,x => x.Category == "OBSOLETE");
        Assert.Equal(1,group.Protected);
        Assert.Equal(0,group.Due);
        Assert.False(r.DeletionAuthorized);
        Assert.False(r.ArchivalExecuted);
    }

    [Fact]
    public void Evidence_is_stable_for_reordering_and_changes_with_category_or_bytes()
    {
        Assert.Equal(Run(A,B).EvidenceSha256,Run(B,A).EvidenceSha256);
        Assert.NotEqual(Run(A).EvidenceSha256,Run(A with { DeclaredBytes = 101 }).EvidenceSha256);
        Assert.NotEqual(Run(A).EvidenceSha256,Run(A with { ArchiveCategory = "SCIENTIFIC" }).EvidenceSha256);
    }

    [Fact]
    public void Rejects_duplicate_identity_and_invalid_declarations()
    {
        Assert.Throws<ArgumentException>(() => Run(A,A));
        Assert.Throws<ArgumentException>(() => Run(A with { ArchiveCategory = "UNKNOWN" }));
        Assert.Throws<ArgumentException>(() => Run(A with { CreatedOn = AsOf.AddDays(1) }));
        Assert.Throws<ArgumentException>(() => Run(A with { Id = "REAL-A" }));
        Assert.Throws<ArgumentException>(() => Run(A with { DeclaredBytes = -1 }));
    }
}