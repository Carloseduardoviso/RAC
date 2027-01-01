using System.Text.Json;
using RAC.Application;
using Cash = RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Snapshot = RAC.Application.RacSyntheticPortfolioCombinedSnapshot;
using Combined = RAC.Application.RacSyntheticPortfolioCombinedReview;
using Account = RAC.Application.RacSyntheticPortfolioCashReview.ExpectedAccount;
using Positions = RAC.Application.RacSyntheticPortfolioPositionReview;

namespace RAC.Tests;

public sealed class RacSyntheticPortfolioCombinedSnapshotTests
{
    private static readonly DateOnly Start = new(2026,1,1), End = new(2026,2,1);
    private static readonly DateTimeOffset At = new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly Account A = new("SYNTH_A","SYNTH_INSTITUTION1","SYNTH_ACCOUNT1","BRL");
    private static readonly Account B = new("SYNTH_A","SYNTH_INSTITUTION2","SYNTH_ACCOUNT2","BRL");
    private static readonly Account C = new("SYNTH_B","SYNTH_INSTITUTION1","SYNTH_ACCOUNT3","USD");
    private static readonly Positions.Position Equity = new("SYNTH_EQUITY","EQUITY",2,1000,1200);
    private static readonly Positions.Position Fund = new("SYNTH_FUND","FII",1.25m,100,150);
    private static readonly Positions.Position Other = new("SYNTH_OTHER","ETF",1,200,250);

    private static RacSyntheticPortfolioRegistry Registry()
    {
        var registry=new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A","A",At);
        registry.Create("SYNTH_B","B",At);
        return registry;
    }

    private static string Fixture(Account account)=>
        $"source,account,currency,start,end,opening,closing,count\n{account.InstitutionId},{account.AccountId},{account.Currency},2026-01-01,2026-02-01,1000,1300,2\nline,booked,kind,amount\nSYNTH_1,2026-01-05,Contribution,500\nSYNTH_2,2026-01-08,Expense,200";

    private static Cash CashFixture(RacSyntheticPortfolioRegistry? registry=null)=>
        Cash.Create(registry??Registry(),Start,End,[A,B,C],[Fixture(A),Fixture(B),Fixture(C)]);
    private static Positions.Declaration[] Declarations()=>[new(A,[Equity,Fund]),new(B,[Equity]),new(C,[Other])];
    private static Positions.Statement[] Statements(Positions.Declaration[] declarations)=>
        declarations.Select(x=>new Positions.Statement(x.Scope,End,x.Positions)).ToArray();
    private static byte[] Persist(Snapshot snapshot)
    {
        using var stream=new MemoryStream();
        snapshot.Save(stream);
        return stream.ToArray();
    }
    private static Snapshot Restore(Snapshot snapshot)
    {
        using var stream=new MemoryStream(Persist(snapshot),writable:false);
        return Snapshot.Load(stream);
    }
    private static byte[] Export(Snapshot snapshot)
    {
        using var stream=new MemoryStream();
        snapshot.ExportReviewJson(stream);
        return stream.ToArray();
    }

    [Fact]
    public void Restores_cash_identity_cutoff_and_positions_without_external_fixtures()
    {
        var registry=Registry();
        var cash=CashFixture(registry);
        var declarations=Declarations();
        var statements=Statements(declarations);
        using var before=new MemoryStream();
        Combined.ExportJson(before,cash,declarations,statements);
        var snapshot=Snapshot.Create(cash,declarations,statements);

        // Later callers need only the snapshot bytes, not the input position fixtures.
        registry.Edit("SYNTH_A",1,"later revision",At.AddDays(1));
        declarations[0]=new(A,[]);
        statements[0]=new(A,End,[]);
        var restored=Restore(snapshot);
        Assert.Equal(snapshot.SnapshotSha256,restored.SnapshotSha256);
        Assert.Equal(Persist(snapshot),Persist(restored));
        Assert.Equal(before.ToArray(),Export(restored));
        Assert.Equal(End,restored.Report.AsOf);
        Assert.Equal(cash.SnapshotSha256,restored.Report.CashSnapshotSha256);
        var brl=Assert.Single(restored.Report.Portfolios,x=>x.Currency=="BRL");
        Assert.Equal(1,brl.PortfolioVersion);
        Assert.Equal("A",brl.PortfolioName);
        Assert.Equal(2600L,brl.ClosingCashMinorUnits);
        Assert.Equal(2550L,brl.PositionsMarkedMinorUnits);
        Assert.Equal(5150L,brl.DeclaredCombinedMinorUnits);
        Assert.Equal(1550L,Assert.Single(restored.Report.Portfolios,x=>x.Currency=="USD").DeclaredCombinedMinorUnits);
        Assert.False(restored.Report.TradingAuthorized);
        Assert.False(restored.Report.TransferAuthorized);
        Assert.False(restored.Report.CustodyVerified);
        Assert.False(restored.Report.MarketPricesVerified);
    }

    [Fact]
    public void Canonical_snapshot_is_order_and_decimal_scale_independent()
    {
        var cash=CashFixture();
        var declarations=Declarations();
        var first=Snapshot.Create(cash,declarations,Statements(declarations));
        var reordered=declarations.Reverse().Select(d=>d with
        {
            Positions=d.Positions.Reverse().Select(p=>p.AssetId==Fund.AssetId?p with{Quantity=1.2500m}:p).ToArray()
        }).ToArray();
        var second=Snapshot.Create(cash,reordered,Statements(reordered).Reverse().ToArray());
        Assert.Equal(first.SnapshotSha256,second.SnapshotSha256);
        Assert.Equal(Persist(first),Persist(second));
        Assert.Equal(Export(first),Export(second));
    }

    [Fact]
    public void Explicit_empty_position_statement_remains_distinct_from_missing_after_restore()
    {
        var cash=CashFixture();
        var declarations=Declarations();
        declarations[1]=new(B,[]);
        var statements=Statements(declarations);
        var empty=Restore(Snapshot.Create(cash,declarations,statements));
        var missing=Restore(Snapshot.Create(cash,declarations,[statements[0],statements[2]]));
        Assert.NotEqual(empty.SnapshotSha256,missing.SnapshotSha256);
        Assert.True(empty.Report.Complete);
        Assert.Equal("RECONCILED",Assert.Single(empty.Report.Accounts,x=>x.Scope==B).PositionStatus);
        Assert.Equal(1350L,Assert.Single(empty.Report.Portfolios,x=>x.Currency=="BRL").PositionsMarkedMinorUnits);
        Assert.False(missing.Report.Complete);
        Assert.Equal("STATEMENT_MISSING",Assert.Single(missing.Report.Accounts,x=>x.Scope==B).PositionStatus);
        Assert.Null(Assert.Single(missing.Report.Portfolios,x=>x.Currency=="BRL").DeclaredCombinedMinorUnits);
        Assert.Equal(1550L,Assert.Single(missing.Report.Portfolios,x=>x.Currency=="USD").DeclaredCombinedMinorUnits);
    }

    [Fact]
    public void Snapshot_identity_binds_declared_position_inputs_to_exact_cash_cutoff()
    {
        var cash=CashFixture();
        var declarations=Declarations();
        var original=Snapshot.Create(cash,declarations,Statements(declarations));
        declarations[0]=new(A,[Equity with{MarkedMinorUnits=1201},Fund]);
        var changed=Snapshot.Create(cash,declarations,Statements(declarations));
        Assert.NotEqual(original.SnapshotSha256,changed.SnapshotSha256);
        Assert.Equal(cash.SnapshotSha256,changed.Report.CashSnapshotSha256);
        var wrongDate=Statements(declarations);
        wrongDate[0]=wrongDate[0] with{AsOf=End.AddDays(-1)};
        Assert.Throws<ArgumentException>(()=>Snapshot.Create(cash,declarations,wrongDate));
        Assert.Throws<ArgumentException>(()=>Snapshot.Create(cash,[declarations[0],declarations[2]],[wrongDate[2]]));
    }

    [Fact]
    public void Truncated_or_noncanonical_snapshot_bytes_do_not_reopen()
    {
        var declarations=Declarations();
        var bytes=Persist(Snapshot.Create(CashFixture(),declarations,Statements(declarations)));
        using var truncated=new MemoryStream(bytes[..^1],writable:false);
        Assert.Throws<InvalidDataException>(()=>Snapshot.Load(truncated));
        using var alternate=new MemoryStream(bytes.Concat(new byte[]{32}).ToArray(),writable:false);
        Assert.Throws<InvalidDataException>(()=>Snapshot.Load(alternate));
        using var document=JsonDocument.Parse(bytes);
        Assert.Equal("RAC_SYNTHETIC_PORTFOLIO_COMBINED_SNAPSHOT_V1",
            document.RootElement.GetProperty("Content").GetProperty("Schema").GetString());
    }

    [Fact]
    public void Save_and_review_export_preserve_existing_destination_bytes()
    {
        var declarations=Declarations();
        var snapshot=Snapshot.Create(CashFixture(),declarations,Statements(declarations));
        using var output=new MemoryStream();
        output.WriteByte(42);output.Position=0;
        Assert.Throws<ArgumentException>(()=>snapshot.Save(output));
        Assert.Throws<ArgumentException>(()=>snapshot.ExportReviewJson(output));
        Assert.Equal(new byte[]{42},output.ToArray());
    }
}
