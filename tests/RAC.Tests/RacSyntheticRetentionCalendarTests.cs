using RAC.Application;
using static RAC.Application.RacSyntheticRetentionCalendar;
namespace RAC.Tests;
public sealed class RacSyntheticRetentionCalendarTests
{
    private static readonly DateOnly AsOf=new(2026,1,31);
    private static readonly Item A=new("demo-a",Category.General,new(2026,1,1),30,false);
    private static Report Run(params Item[] rows)=>Review("SYNTHETIC_ONLY",AsOf,rows);
    [Fact]
    public void Review_date_is_inclusive_and_not_a_deletion_date()
    {
        var r=Run(A);var x=Assert.Single(r.Rows);
        Assert.Equal(AsOf,x.ReviewDate);Assert.Equal("REVIEW_DUE",x.Status);
        Assert.False(r.DeletionAuthorized);Assert.False(r.ArchivalExecuted);
    }
    [Fact]
    public void Future_review_date_is_not_due()
    {
        var x=Assert.Single(Run(A with{ReviewAfterDays=31}).Rows);
        Assert.Equal(new DateOnly(2026,2,1),x.ReviewDate);Assert.Equal("REVIEW_NOT_DUE",x.Status);
    }
    [Fact]
    public void Protected_categories_and_declared_holds_are_preserved()
    {
        var r=Run(A with{Category=Category.Financial},A with{Id="demo-b",Category=Category.Audit},
            A with{Id="demo-c",DeclaredHold=true});
        Assert.All(r.Rows,x=>Assert.Equal("PROTECTED_REVIEW_ONLY",x.Status));
        Assert.Equal(3,r.ProtectedCount);Assert.Equal(0,r.ReviewDueCount);
    }
    [Fact]
    public void Missing_review_interval_remains_unknown_not_zero()
    {
        var r=Run(A with{ReviewAfterDays=null});
        var x=Assert.Single(r.Rows);Assert.Null(x.ReviewDate);
        Assert.Equal("REVIEW_DATE_UNKNOWN",x.Status);Assert.Equal(1,r.UnknownCount);
    }
    [Fact]
    public void Digest_is_order_independent_and_preserves_hold()
    {
        var b=A with{Id="demo-b"};
        Assert.Equal(Run(A,b).EvidenceSha256,Run(b,A).EvidenceSha256);
        Assert.NotEqual(Run(A,b).EvidenceSha256,Run(A,b with{DeclaredHold=true}).EvidenceSha256);
    }
    [Fact]
    public void Rejects_live_mode_duplicate_ids_and_invalid_dates()
    {
        Assert.Throws<ArgumentException>(()=>Review("LIVE",AsOf,[A]));
        Assert.Throws<ArgumentException>(()=>Run(A,A));
        Assert.Throws<ArgumentException>(()=>Run(A with{Id="real-a"}));
        Assert.Throws<ArgumentException>(()=>Run(A with{ReviewAfterDays=-1}));
        Assert.Throws<ArgumentException>(()=>Run(A with{CreatedOn=AsOf.AddDays(1)}));
        Assert.Throws<ArgumentException>(()=>Run(A with{Category=(Category)999}));
    }
}
