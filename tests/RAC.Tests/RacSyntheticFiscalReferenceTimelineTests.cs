using RAC.Application;
using Timeline = RAC.Application.RacSyntheticFiscalReferenceTimeline;

namespace RAC.Tests;

public sealed class RacSyntheticFiscalReferenceTimelineTests
{
    private static readonly DateOnly Start = new(2026, 1, 1);
    private static readonly DateOnly Boundary = new(2026, 7, 1);
    private static readonly DateOnly End = new(2027, 1, 1);
    private static Timeline.Reference Item(string id, DateOnly from, DateOnly until, DateOnly? reviewed = null)
        => new("DEMO-REGION-A", "DEMO-CLASS-A", id, from, until, reviewed);
    private static Timeline.Report Inspect(DateOnly day, params Timeline.Reference[] items)
        => Timeline.Inspect("DEMO-REGION-A", "DEMO-CLASS-A", day, items);

    [Fact]
    public void Adjacent_periods_have_no_overlap_and_end_is_exclusive()
    {
        var old = Item("DEMO-REF-1", Start, Boundary, Start);
        var next = Item("DEMO-REF-2", Boundary, End);
        Assert.Equal(1, Inspect(Boundary.AddDays(-1), old, next).MatchingCount);
        var report = Inspect(Boundary, old, next);
        Assert.Equal(1, report.MatchingCount);
        Assert.Equal(0, report.ReviewRecordedCount);
        Assert.Equal("SINGLE_DECLARED_REFERENCE", report.Status);
        Assert.Equal("SYNTHETIC_ONLY", report.Scope);
        Assert.Equal("NO_REFERENCE", Inspect(End, old, next).Status);
    }

    [Fact]
    public void Overlapping_references_are_reported_without_selecting_one()
    {
        var first = Item("DEMO-REF-1", Start, End, Start);
        var second = Item("DEMO-REF-2", Boundary, End, Boundary);
        var report = Inspect(Boundary, first, second);
        Assert.Equal("OVERLAPPING_REFERENCES", report.Status);
        Assert.Equal(2, report.MatchingCount);
        Assert.Equal(2, report.ReviewRecordedCount);
        Assert.Equal(report, Inspect(Boundary, second, first));
    }

    [Fact]
    public void Scope_is_exact_and_future_review_is_not_counted()
    {
        var item = Item("DEMO-REF-1", Start, End, Boundary.AddDays(1));
        var other = Item("DEMO-REF-2", Start, End, Start) with { Jurisdiction = "DEMO-REGION-B" };
        var otherClass = Item("DEMO-REF-3", Start, End, Start) with { AssetClass = "DEMO-CLASS-B" };
        var report = Inspect(Boundary, item, other, otherClass);
        Assert.Equal(1, report.MatchingCount);
        Assert.Equal(0, report.ReviewRecordedCount);
    }

    [Fact]
    public void Invalid_periods_duplicates_and_nonfictional_labels_are_refused()
    {
        var item = Item("DEMO-REF-1", Start, End);
        Assert.Throws<ArgumentException>(() => Inspect(Boundary, item, item));
        Assert.Throws<ArgumentException>(() => Inspect(Boundary, item with { UntilExclusive = Start }));
        Assert.Throws<ArgumentException>(() => Inspect(Boundary, item with { Jurisdiction = "BR" }));
        Assert.Throws<ArgumentException>(() => Inspect(Boundary, item with { ReferenceId = "REAL-RULE" }));
        Assert.Throws<ArgumentException>(() => Timeline.Inspect("BR", "DEMO-CLASS-A", Boundary, [item]));
    }

    [Fact]
    public void Empty_catalog_explicitly_reports_no_reference_and_bounds_input()
    {
        Assert.Equal("NO_REFERENCE", Inspect(Boundary).Status);
        Assert.Throws<ArgumentException>(() => Inspect(Boundary, Enumerable.Range(0, 101)
            .Select(i => Item("DEMO-REF-" + i, Start, End)).ToArray()));
    }
}
