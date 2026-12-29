using Review = RAC.Application.RacSyntheticPreferenceRevisionSummary;

namespace RAC.Tests;

public sealed class RacSyntheticPreferenceRevisionSummaryTests
{
    private static readonly DateOnly Day = new(2026,12,29);
    private static Review.Revision Item(string id,int version,string mode,string profile="DEMO-PROFILE-A",
        string notice="DEMO-NOTICE-A")=>new(id,version,Day.AddDays(version),mode,profile,notice);

    [Fact]
    public void Counts_fictional_mode_labels_without_granting_authority()
    {
        var r=Review.Summarize([Item("DEMO-WALLET-A",1,"READ_ONLY"), Item("DEMO-WALLET-A",2,"MANUAL_ASSISTED"),
            Item("DEMO-WALLET-A",3,"AUTOMATIC_DECLARED")]);
        Assert.Equal("SYNTHETIC_ONLY",r.Scope);
        Assert.Equal(1,r.ReadOnlyDeclarations);
        Assert.Equal(1,r.AssistedDeclarations);
        Assert.Equal(1,r.AutomaticDeclarations);
        Assert.False(r.OperationalModeChanged);
        Assert.False(r.AccessAuthorized);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void Rejects_unknown_modes_and_nonfictional_portfolio_labels()
    {
        var a=Item("DEMO-WALLET-A",1,"READ_ONLY");
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a with {ModeLabel="LIVE"}]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a with {PortfolioId="REAL"}]));
    }

    [Fact]
    public void Counts_declaration_revisions_and_changes_per_separate_portfolio()
    {
        var a=Item("DEMO-WALLET-A",1,"READ_ONLY");
        var b=Item("DEMO-WALLET-A",2,"READ_ONLY","DEMO-PROFILE-B","DEMO-NOTICE-B");
        var c=Item("DEMO-WALLET-B",1,"READ_ONLY");
        var report=Review.Summarize([c,b,a]);
        Assert.Equal(2,report.PortfolioCount);
        Assert.Equal(3,report.RevisionCount);
        Assert.Equal(1,report.ProfileReferenceChanges);
        Assert.Equal(1,report.NotificationReferenceChanges);
        Assert.Equal(report,Review.Summarize([a,b,c]));
    }

    [Fact]
    public void Rejects_duplicate_skipped_and_out_of_order_dated_revisions()
    {
        var a=Item("DEMO-WALLET-A",1,"READ_ONLY");
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a,a]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a,Item("DEMO-WALLET-A",3,"READ_ONLY")]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a,Item("DEMO-WALLET-A",2,"READ_ONLY") with{RecordedOn=a.RecordedOn.AddDays(-1)}]));
    }

    [Fact]
    public void Rejects_real_profile_and_notice_labels_and_excess_records()
    {
        var a=Item("DEMO-WALLET-A",1,"READ_ONLY");
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a with{ProfileReference="REAL-PROFILE"}]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize([a with{NotificationReference="EMAIL"}]));
        Assert.Throws<ArgumentException>(()=>Review.Summarize(Enumerable.Range(1,101)
            .Select(i=>Item("DEMO-WALLET-"+i,1,"READ_ONLY")).ToArray()));
    }
}
