using Inventory = RAC.Application.RacSyntheticRegulatoryNoticeInventory;

namespace RAC.Tests;

public sealed class RacSyntheticRegulatoryNoticeInventoryTests
{
    private static readonly DateOnly Day = new(2026, 6, 1);
    private static Inventory.Notice Notice(int version, int offset, int effective, int? reviewed = null)
        => new("DEMO-SOURCE-A", "DEMO-NOTICE-A", version, Day.AddDays(offset),
            Day.AddDays(effective), reviewed is int r ? Day.AddDays(r) : null);
    private static Inventory.Report Inspect(params Inventory.Notice[] notices) => Inventory.Inspect(Day, notices);

    [Fact]
    public void Counts_publication_effective_and_review_dates_separately()
    {
        var report = Inspect(Notice(1,-30,-15,-10), Notice(2,-10,5), Notice(3,5,10));
        Assert.Equal("SYNTHETIC_ONLY", report.Scope);
        Assert.Equal(2, report.PublishedCount);
        Assert.Equal(1, report.EffectiveDateReachedCount);
        Assert.Equal(1, report.DeclaredReviewedCount);
        Assert.Equal(1, report.FuturePublicationCount);
    }

    [Fact]
    public void Version_gaps_are_visible_but_no_version_is_selected()
    {
        var report = Inspect(Notice(1,-20,-15), Notice(3,-10,-5));
        Assert.Equal(1, report.SeriesWithVersionGaps);
        Assert.Equal(2, report.EffectiveDateReachedCount);
        Assert.Equal(report, Inspect(Notice(3,-10,-5), Notice(1,-20,-15)));
    }

    [Fact]
    public void Future_review_does_not_count_and_sources_remain_separate()
    {
        var report = Inspect(Notice(1,-20,-10,1), Notice(1,-15,-5,-3)
            with {SourceId="DEMO-SOURCE-B"});
        Assert.Equal(2, report.PublishedCount);
        Assert.Equal(1, report.DeclaredReviewedCount);
        Assert.Equal(0, report.SeriesWithVersionGaps);
    }

    [Fact]
    public void Inconsistent_or_duplicate_notice_metadata_is_refused()
    {
        var notice = Notice(1,-10,-5);
        Assert.Throws<ArgumentException>(() => Inspect(notice,notice));
        Assert.Throws<ArgumentException>(() => Inspect(notice with {Version=0}));
        Assert.Throws<ArgumentException>(() => Inspect(notice with {SourceId="REAL-SOURCE"}));
        Assert.Throws<ArgumentException>(() => Inspect(notice with {EffectiveOn=Day.AddDays(-11)}));
        Assert.Throws<ArgumentException>(() => Inspect(notice with {ReviewedOn=Day.AddDays(-11)}));
        Assert.Throws<ArgumentException>(() => Inspect(Notice(1,-10,-5), Notice(2,-20,-15)));
    }

    [Fact]
    public void Missing_data_is_zero_and_input_is_bounded()
    {
        Assert.Equal(0, Inspect().PublishedCount);
        Assert.Throws<ArgumentException>(() => Inspect(Enumerable.Range(1,101)
            .Select(i => Notice(i,-10,-5)).ToArray()));
    }
}
