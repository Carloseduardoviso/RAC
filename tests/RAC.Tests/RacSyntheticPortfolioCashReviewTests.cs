using RAC.Application;
using Review = RAC.Application.RacSyntheticPortfolioCashReview;

namespace RAC.Tests;

public sealed class RacSyntheticPortfolioCashReviewTests
{
    private static readonly DateOnly Start=new(2026,1,1), End=new(2026,2,1);
    private static readonly Review.ExpectedAccount A=new("SYNTH_A","SYNTH_BROKER1","SYNTH_ACCOUNT1","BRL");
    private static readonly Review.ExpectedAccount B=new("SYNTH_A","SYNTH_BROKER2","SYNTH_ACCOUNT2","BRL");
    private static readonly Review.ExpectedAccount C=new("SYNTH_B","SYNTH_BROKER1","SYNTH_ACCOUNT3","USD");
    private static RacSyntheticPortfolioRegistry Registry()
    {
        var registry=new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A","A",new(2026,1,1,0,0,0,TimeSpan.Zero));
        registry.Create("SYNTH_B","B",new(2026,1,1,0,0,0,TimeSpan.Zero));
        return registry;
    }
    private static string Fixture(Review.ExpectedAccount a,int closing=1300) =>
        $"source,account,currency,start,end,opening,closing,count\n{a.InstitutionId},{a.AccountId},{a.Currency},2026-01-01,2026-02-01,1000,{closing},2\nline,booked,kind,amount\nSYNTH_1,2026-01-05,Contribution,500\nSYNTH_2,2026-01-08,Expense,200";

    [Fact]
    public void Reconciles_multiple_fictional_brokers_without_combining_currencies()
    {
        var report=Review.Build(Registry(),Start,End,[A,B,C],[Fixture(A),Fixture(B),Fixture(C)]);
        Assert.True(report.Complete);
        Assert.Equal(2,report.Portfolios.Count);
        var brl=Assert.Single(report.Portfolios,x=>x.PortfolioId=="SYNTH_A");
        Assert.Equal("BRL",brl.Currency);
        Assert.Equal(2,brl.ExpectedAccounts);
        Assert.Equal(2,brl.ReconciledAccounts);
        Assert.Equal(2000L,brl.OpeningMinorUnits);
        Assert.Equal(2600L,brl.ClosingMinorUnits);
        Assert.Equal(1000L,brl.ContributionsMinorUnits);
        Assert.Equal(400L,brl.ExpensesMinorUnits);
        var usd=Assert.Single(report.Portfolios,x=>x.PortfolioId=="SYNTH_B");
        Assert.Equal("USD",usd.Currency);
        Assert.Equal(1300L,usd.ClosingMinorUnits);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.CustodyVerified);
    }

    [Fact]
    public void Missing_expected_account_withholds_only_its_group_totals()
    {
        var report=Review.Build(Registry(),Start,End,[A,B,C],[Fixture(A),Fixture(C)]);
        Assert.False(report.Complete);
        var brl=Assert.Single(report.Portfolios,x=>x.PortfolioId=="SYNTH_A");
        Assert.Equal(2,brl.ExpectedAccounts);
        Assert.Equal(1,brl.ReconciledAccounts);
        Assert.Null(brl.OpeningMinorUnits);
        Assert.Null(brl.ClosingMinorUnits);
        Assert.Equal("MISSING",Assert.Single(report.Accounts,x=>x.Scope==B).Status);
        Assert.Equal(1300L,Assert.Single(report.Portfolios,x=>x.PortfolioId=="SYNTH_B").ClosingMinorUnits);
    }

    [Fact]
    public void Discrepant_balance_is_reported_without_partial_group_totals()
    {
        var report=Review.Build(Registry(),Start,End,[A,B,C],[Fixture(A),Fixture(B,1400),Fixture(C)]);
        Assert.False(report.Complete);
        Assert.Equal("RECONCILIATION_REQUIRED",Assert.Single(report.Accounts,x=>x.Scope==B).Status);
        Assert.Equal(-100L,Assert.Single(report.Accounts,x=>x.Scope==B).DifferenceMinorUnits);
        Assert.Null(Assert.Single(report.Portfolios,x=>x.PortfolioId=="SYNTH_A").ClosingMinorUnits);
    }

    [Fact]
    public void Snapshot_digest_is_order_independent_and_preserves_registry_revision()
    {
        var registry=Registry();
        var first=Review.Build(registry,Start,End,[A,B,C],[Fixture(A),Fixture(B),Fixture(C)]);
        var second=Review.Build(registry,Start,End,[C,B,A],[Fixture(C),Fixture(B),Fixture(A)]);
        Assert.Equal(first.EvidenceSha256,second.EvidenceSha256);
        registry.Edit("SYNTH_A",1,"A revised",new(2026,1,2,0,0,0,TimeSpan.Zero));
        var revised=Review.Build(registry,Start,End,[A,B,C],[Fixture(A),Fixture(B),Fixture(C)]);
        Assert.NotEqual(first.EvidenceSha256,revised.EvidenceSha256);
        Assert.Equal(2,Assert.Single(revised.Portfolios,x=>x.PortfolioId=="SYNTH_A").PortfolioVersion);
        Assert.Equal(2600L,Assert.Single(revised.Portfolios,x=>x.PortfolioId=="SYNTH_A").ClosingMinorUnits);
        Assert.Equal(2,registry.History("SYNTH_A").Count);
    }

    [Fact]
    public void Rejects_duplicate_unexpected_or_wrong_period_statements()
    {
        Assert.Throws<ArgumentException>(()=>Review.Build(Registry(),Start,End,[A,B,C],[Fixture(A),Fixture(A)]));
        Assert.Throws<ArgumentException>(()=>Review.Build(Registry(),Start,End,[A,B,C],[Fixture(A with { AccountId="SYNTH_UNKNOWN" })]));
        Assert.Throws<ArgumentException>(()=>Review.Build(Registry(),Start,new(2026,3,1),[A,B,C],[Fixture(A)]));
    }

    [Fact]
    public void Rejects_missing_or_archived_portfolio_scope_and_account_reuse()
    {
        Assert.Throws<ArgumentException>(()=>Review.Build(Registry(),Start,End,[A,B],[Fixture(A)]));
        Assert.Throws<ArgumentException>(()=>Review.Build(Registry(),Start,End,[A,B,C,A with { PortfolioId="SYNTH_B" }],[]));
        var registry=Registry();
        registry.Archive("SYNTH_B",1,new(2026,1,2,0,0,0,TimeSpan.Zero));
        Assert.Throws<ArgumentException>(()=>Review.Build(registry,Start,End,[A,B,C],[Fixture(A)]));
        Assert.Equal(2,registry.List(true).Count);
    }
    private static byte[] Export(RacSyntheticPortfolioRegistry registry, Review.ExpectedAccount[] accounts, string[] statements)
    {
        using var stream = new MemoryStream();
        Review.ExportJson(stream, registry, Start, End, accounts, statements);
        return stream.ToArray();
    }

    [Fact]
    public void Export_preserves_currency_versions_and_report_digest()
    {
        var registry = Registry();
        registry.Edit("SYNTH_A", 1, "A revised", new(2026,1,2,0,0,0,TimeSpan.Zero));
        var expected = Review.Build(registry, Start, End, [A,B,C], [Fixture(A),Fixture(B),Fixture(C)]);
        using var json = System.Text.Json.JsonDocument.Parse(Export(registry, [A,B,C], [Fixture(A),Fixture(B),Fixture(C)]));
        var root = json.RootElement;
        Assert.Equal("RAC_SYNTHETIC_PORTFOLIO_CASH_EXPORT_V1", root.GetProperty("Schema").GetString());
        var report = root.GetProperty("Report");
        Assert.Equal(expected.EvidenceSha256, report.GetProperty("EvidenceSha256").GetString());
        Assert.Equal("SYNTHETIC_ONLY", report.GetProperty("Scope").GetString());
        Assert.Equal(2, report.GetProperty("Portfolios").GetArrayLength());
        var brl = report.GetProperty("Portfolios")[0];
        Assert.Equal("BRL", brl.GetProperty("Currency").GetString());
        Assert.Equal(2, brl.GetProperty("PortfolioVersion").GetInt32());
        Assert.Equal(2600L, brl.GetProperty("ClosingMinorUnits").GetInt64());
        Assert.Equal("USD", report.GetProperty("Portfolios")[1].GetProperty("Currency").GetString());
        Assert.False(report.GetProperty("TradingAuthorized").GetBoolean());
        Assert.False(report.GetProperty("TransferAuthorized").GetBoolean());
        Assert.False(report.GetProperty("CustodyVerified").GetBoolean());
        Assert.Equal(2, registry.History("SYNTH_A").Count);
    }

    [Fact]
    public void Export_is_byte_identical_for_permuted_inputs()
    {
        var registry = Registry();
        Assert.Equal(Export(registry, [A,B,C], [Fixture(A),Fixture(B),Fixture(C)]),
            Export(registry, [C,B,A], [Fixture(C),Fixture(B),Fixture(A)]));
    }

    [Fact]
    public void Export_distinguishes_missing_amounts_from_zero_and_keeps_other_group()
    {
        using var json = System.Text.Json.JsonDocument.Parse(Export(Registry(), [A,B,C], [Fixture(A),Fixture(C)]));
        var report = json.RootElement.GetProperty("Report");
        Assert.False(report.GetProperty("Complete").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, report.GetProperty("Portfolios")[0].GetProperty("ClosingMinorUnits").ValueKind);
        Assert.Equal(0L, report.GetProperty("Portfolios")[1].GetProperty("FeesMinorUnits").GetInt64());
        Assert.Equal("MISSING", report.GetProperty("Accounts")[1].GetProperty("Status").GetString());
    }

    [Fact]
    public void Export_keeps_discrepancy_and_does_not_emit_partial_totals()
    {
        using var json = System.Text.Json.JsonDocument.Parse(Export(Registry(), [A,B,C], [Fixture(A),Fixture(B,1400),Fixture(C)]));
        var report = json.RootElement.GetProperty("Report");
        Assert.Equal(-100L, report.GetProperty("Accounts")[1].GetProperty("DifferenceMinorUnits").GetInt64());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, report.GetProperty("Portfolios")[0].GetProperty("OpeningMinorUnits").ValueKind);
    }

    [Fact]
    public void Export_rejects_invalid_input_without_writing_and_preserves_existing_output()
    {
        using var empty = new MemoryStream();
        Assert.Throws<ArgumentException>(() => Review.ExportJson(empty, Registry(), Start, End, [A,B,C], [Fixture(A),Fixture(A)]));
        Assert.Equal(0L, empty.Length);
        using var existing = new MemoryStream(new byte[] { 42 });
        Assert.Throws<ArgumentException>(() => Review.ExportJson(existing, Registry(), Start, End, [A,B,C], [Fixture(A),Fixture(B),Fixture(C)]));
        Assert.Equal(new byte[] { 42 }, existing.ToArray());
    }
    [Fact]
    public void Browser_fixture_is_reproducible_from_the_real_export()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "docs", "fixtures", "portfolio-cash-review-v1.json");
            if (!File.Exists(path)) continue;
            var actual = Export(Registry(), [A,B,C], [Fixture(A),Fixture(B,1400),Fixture(C)]);
            Assert.Equal(File.ReadAllBytes(path), actual);
            return;
        }
        Assert.Fail("Versioned fictional browser fixture was not found.");
    }
}