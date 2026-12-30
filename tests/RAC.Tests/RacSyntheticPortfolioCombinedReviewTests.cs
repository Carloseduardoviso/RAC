using System.Text.Json;
using RAC.Application;
using Cash = RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Account = RAC.Application.RacSyntheticPortfolioCashReview.ExpectedAccount;
using Positions = RAC.Application.RacSyntheticPortfolioPositionReview;
using Combined = RAC.Application.RacSyntheticPortfolioCombinedReview;

namespace RAC.Tests;

public sealed class RacSyntheticPortfolioCombinedReviewTests
{
    private static readonly DateOnly Start = new(2026,1,1), End = new(2026,2,1);
    private static readonly DateTimeOffset At = new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly Account A = new("SYNTH_A","SYNTH_BROKER1","SYNTH_ACCOUNT1","BRL");
    private static readonly Account B = new("SYNTH_A","SYNTH_BROKER2","SYNTH_ACCOUNT2","BRL");
    private static readonly Account C = new("SYNTH_B","SYNTH_BROKER1","SYNTH_ACCOUNT3","USD");
    private static readonly Positions.Position Equity = new("SYNTH_EQUITY","EQUITY",2,1000,1200);
    private static readonly Positions.Position Crypto = new("SYNTH_CRYPTO","CRYPTO",0.125m,200,250);
    private static RacSyntheticPortfolioRegistry Registry()
    {
        var r = new RacSyntheticPortfolioRegistry();
        r.Create("SYNTH_A","A",At); r.Create("SYNTH_B","B",At);
        r.Edit("SYNTH_A",1,"A revised",At.AddDays(1));
        return r;
    }
    private static string Fixture(Account a,int closing=1300)=>
        $"source,account,currency,start,end,opening,closing,count\n{a.InstitutionId},{a.AccountId},{a.Currency},2026-01-01,2026-02-01,1000,{closing},2\nline,booked,kind,amount\nSYNTH_1,2026-01-05,Contribution,500\nSYNTH_2,2026-01-08,Expense,200";
    private static Cash Snapshot(bool mismatch=false,RacSyntheticPortfolioRegistry? registry=null)=>
        Cash.Create(registry??Registry(),Start,End,[A,B,C],[Fixture(A),Fixture(B,mismatch?1400:1300),Fixture(C)]);
    private static Positions.Declaration[] Declarations()=>[new(A,[Equity]),new(B,[Equity]),new(C,[Crypto])];
    private static Positions.Statement[] Statements()=>Declarations().Select(d=>new Positions.Statement(d.Scope,End,d.Positions)).ToArray();
    private static byte[] Export(Cash cash,Positions.Declaration[]? declarations=null,Positions.Statement[]? statements=null)
    {
        using var s=new MemoryStream(); Combined.ExportJson(s,cash,declarations??Declarations(),statements??Statements()); return s.ToArray();
    }
    [Fact]
    public void Combines_declared_closing_cash_and_marked_positions_per_currency()
    {
        var cash=Snapshot();var r=Combined.Build(cash,Declarations(),Statements());
        Assert.True(r.Complete);
        Assert.Equal(End,r.AsOf);
        Assert.Equal(cash.SnapshotSha256,r.CashSnapshotSha256);
        Assert.Equal(cash.Report.EvidenceSha256,r.CashReviewSha256);
        Assert.Equal(r.PositionReview.EvidenceSha256,r.PositionReviewSha256);
        var brl=Assert.Single(r.Portfolios,p=>p.Currency=="BRL");
        var usd=Assert.Single(r.Portfolios,p=>p.Currency=="USD");
        Assert.Equal(2600L,brl.ClosingCashMinorUnits);
        Assert.Equal(2400L,brl.PositionsMarkedMinorUnits);
        Assert.Equal(5000L,brl.DeclaredCombinedMinorUnits);
        Assert.Equal(1550L,usd.DeclaredCombinedMinorUnits);
        Assert.False(r.TradingAuthorized);Assert.False(r.TransferAuthorized);
        Assert.False(r.CustodyVerified);Assert.False(r.MarketPricesVerified);
    }
    [Fact]
    public void Restored_cash_replays_identical_combined_json_and_keeps_original_registry_revision()
    {
        var registry=Registry();var cash=Snapshot(registry:registry);using var file=new MemoryStream();
        cash.Save(file);file.Position=0;
        registry.Edit("SYNTH_A",2,"later revision",At.AddDays(2));
        var recovered=Cash.Load(file);
        Assert.Equal(Export(cash),Export(recovered));
        Assert.Equal(2,Assert.Single(Combined.Build(recovered,Declarations(),Statements()).Portfolios,p=>p.Currency=="BRL").PortfolioVersion);
        Assert.Equal(Export(cash),Export(cash,Declarations().Reverse().ToArray(),Statements().Reverse().ToArray()));
    }
    [Fact]
    public void Cash_discrepancy_withholds_combined_group_but_keeps_declared_position_and_other_currency()
    {
        var report=Combined.Build(Snapshot(mismatch:true),Declarations(),Statements());
        var brl=Assert.Single(report.Portfolios,p=>p.Currency=="BRL");
        Assert.False(report.Complete);Assert.Null(brl.ClosingCashMinorUnits);Assert.Null(brl.DeclaredCombinedMinorUnits);
        Assert.Equal(2400L,brl.PositionsMarkedMinorUnits);
        Assert.Equal(1550L,Assert.Single(report.Portfolios,p=>p.Currency=="USD").DeclaredCombinedMinorUnits);
    }
    [Fact]
    public void Missing_position_statement_withholds_combined_group_not_other_currency()
    {
        var report=Combined.Build(Snapshot(),Declarations(),[Statements()[0],Statements()[2]]);
        var brl=Assert.Single(report.Portfolios,p=>p.Currency=="BRL");
        Assert.False(report.Complete);Assert.Equal(2600L,brl.ClosingCashMinorUnits);Assert.Null(brl.PositionsMarkedMinorUnits);
        Assert.Null(brl.DeclaredCombinedMinorUnits);
        Assert.Equal("STATEMENT_MISSING",Assert.Single(report.Accounts,p=>p.Scope==B).PositionStatus);
        Assert.Equal(1550L,Assert.Single(report.Portfolios,p=>p.Currency=="USD").DeclaredCombinedMinorUnits);
    }
    [Fact]
    public void Rejects_account_scope_drift_and_mismatched_observation_date()
    {
        var cash=Snapshot();var declarations=Declarations();var statements=Statements();
        Assert.Throws<ArgumentException>(()=>Combined.Build(cash,[declarations[0],declarations[2]],[statements[0],statements[2]]));
        var other=B with {AccountId="SYNTH_OTHER"};
        Assert.Throws<ArgumentException>(()=>Combined.Build(cash,[declarations[0],new(other,[Equity]),declarations[2]],
            [statements[0],new(other,End,[Equity]),statements[2]]));
        statements[0]=statements[0] with {AsOf=End.AddDays(-1)};
        Assert.Throws<ArgumentException>(()=>Combined.Build(cash,declarations,statements));
    }
    [Fact]
    public void Empty_position_statements_are_distinct_from_missing_and_cash_is_preserved()
    {
        var declarations=Declarations().Select(x=>x with {Positions=[]}).ToArray();
        var statements=declarations.Select(x=>new Positions.Statement(x.Scope,End,[])).ToArray();
        var report=Combined.Build(Snapshot(),declarations,statements);
        Assert.True(report.Complete);
        Assert.Equal(2600L,Assert.Single(report.Portfolios,p=>p.Currency=="BRL").DeclaredCombinedMinorUnits);
        Assert.All(report.Portfolios,p=>Assert.Equal(0L,p.PositionsMarkedMinorUnits));
    }
    [Fact]
    public void Export_declares_schema_and_rejects_existing_destination_or_invalid_scope_without_writing()
    {
        var cash=Snapshot();using var json=JsonDocument.Parse(Export(cash));
        Assert.Equal("RAC_SYNTHETIC_PORTFOLIO_COMBINED_EXPORT_V1",json.RootElement.GetProperty("Schema").GetString());
        Assert.False(json.RootElement.GetProperty("Report").GetProperty("TradingAuthorized").GetBoolean());
        using var existing=new MemoryStream();existing.WriteByte(42);existing.Position=0;
        Assert.Throws<ArgumentException>(()=>Combined.ExportJson(existing,cash,Declarations(),Statements()));
        Assert.Equal(new byte[]{42},existing.ToArray());
        using var empty=new MemoryStream();
        Assert.Throws<ArgumentException>(()=>Combined.ExportJson(empty,cash,[],[]));
        Assert.Equal(0L,empty.Length);
    }
}
