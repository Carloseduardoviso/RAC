using Audit=RAC.Application.RacSyntheticGovernanceDeclarationInventory;
namespace RAC.Tests;

public sealed class RacSyntheticGovernanceDeclarationInventoryTests
{
    private static readonly DateOnly Day=new(2026,12,20);
    private static Audit.Declaration Item(string id,int version,int level,DateOnly recorded,DateOnly? until=null,DateOnly? revoked=null)=>
        new(id,version,level,"demo-agent","demo-dept","demo-portfolio","PAPER_DEMO","demo-review",
            recorded,until,revoked);
    private static Audit.Report Inspect(params Audit.Declaration[] records)=>Audit.Inspect("SYNTHETIC_ONLY",Day,records);

    [Fact]
    public void All_six_documentary_levels_are_counted_without_granting_any_access()
    {
        var r=Inspect(Enumerable.Range(0,6).Select(i=>Item("demo-decl-"+i,1,i,Day)).ToArray());
        Assert.Equal(6,r.Levels.Count);
        Assert.Equal(Enumerable.Range(0,6),r.Levels.Select(x=>x.Level));
        Assert.All(r.Levels,x=>Assert.Equal(1,x.DeclarationCount));
        Assert.False(r.AccessAuthorized);
        Assert.False(r.LevelChanged);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void Expired_revoked_future_and_missing_expiry_are_visible_as_documentary_statuses()
    {
        var r=Inspect(Item("demo-a",1,1,Day.AddDays(-3),Day),
            Item("demo-b",1,2,Day.AddDays(-3),Day.AddDays(4),Day.AddDays(-1)),
            Item("demo-c",1,3,Day.AddDays(1)),Item("demo-d",1,0,Day.AddDays(-2)));
        Assert.Equal(new[]{"EXPIRY_DATE_REACHED","REVOCATION_DECLARED","FUTURE_RECORD","EXPIRY_NOT_DECLARED"},
            r.Rows.Select(x=>x.DateStatus));
        Assert.False(r.AccessAuthorized);
    }

    [Fact]
    public void Exact_scope_fields_and_prior_versions_remain_visible_without_selection()
    {
        var a=Item("demo-a",1,0,Day.AddDays(-2));
        var b=Item("demo-a",2,1,Day.AddDays(-1)) with{PortfolioId="demo-other-portfolio"};
        var r=Inspect(b,a);
        Assert.Equal(new[]{1,2},r.Rows.Select(x=>x.Declaration.Version));
        Assert.Equal("demo-portfolio",r.Rows[0].Declaration.PortfolioId);
        Assert.Equal("demo-other-portfolio",r.Rows[1].Declaration.PortfolioId);
        Assert.Equal(r.EvidenceSha256,Inspect(a,b).EvidenceSha256);
        Assert.False(r.PolicyEnforced);
    }

    [Fact]
    public void Rejects_live_scope_invalid_labels_duplicates_and_invalid_dates()
    {
        var a=Item("demo-a",1,0,Day);
        Assert.Throws<ArgumentException>(()=>Audit.Inspect("LIVE",Day,[a]));
        Assert.Throws<ArgumentException>(()=>Inspect(a with{Environment="PRODUCTION"}));
        Assert.Throws<ArgumentException>(()=>Inspect(a with{Level=6}));
        Assert.Throws<ArgumentException>(()=>Inspect(a with{AgentId="actual-agent"}));
        Assert.Throws<ArgumentException>(()=>Inspect(a,a));
        Assert.Throws<ArgumentException>(()=>Inspect(a with{ExpiresOn=Day.AddDays(-1)}));
        Assert.Throws<ArgumentException>(()=>Inspect(a with{RevokedOn=Day.AddDays(-1)}));
    }
    [Fact]
    public void History_gaps_and_date_reverse_are_reported_without_inventing_missing_versions()
    {
        var a=Item("demo-a",1,0,Day);
        var b=Item("demo-a",3,2,Day.AddDays(-1));
        var r=Inspect(a,b);
        Assert.Contains("VERSION_GAP:demo-a",r.Findings);
        Assert.Contains("DATE_ORDER:demo-a",r.Findings);
        Assert.Equal(2,r.Rows.Count);
        Assert.False(r.AccessAuthorized);
    }
}
