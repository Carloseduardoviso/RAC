using RAC.Application;
using Xunit.Abstractions;
using Cash = RAC.Application.RacSyntheticPortfolioCashSnapshot;
using Snapshot = RAC.Application.RacSyntheticPortfolioCombinedSnapshot;
using Account = RAC.Application.RacSyntheticPortfolioCashReview.ExpectedAccount;
using Positions = RAC.Application.RacSyntheticPortfolioPositionReview;

namespace RAC.Tests;

public sealed class RacSyntheticPortfolioCombinedBrowserFixtureTests(ITestOutputHelper output)
{
    [Fact]
    public void Browser_fixture_matches_actual_restored_combined_export_bytes()
    {
        var start = new DateOnly(2026,1,1);
        var end = new DateOnly(2026,2,1);
        var at = new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero);
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A","A",at);
        registry.Create("SYNTH_B","B",at);
        registry.Create("SYNTH_C","C",at);
        var a = new Account("SYNTH_A","SYNTH_INSTITUTION1","SYNTH_ACCOUNT1","BRL");
        var b = new Account("SYNTH_A","SYNTH_INSTITUTION2","SYNTH_ACCOUNT2","BRL");
        var c = new Account("SYNTH_B","SYNTH_INSTITUTION1","SYNTH_ACCOUNT3","USD");
        var d = new Account("SYNTH_C","SYNTH_INSTITUTION1","SYNTH_ACCOUNT4","EUR");
        string Statement(Account x) =>
            $"source,account,currency,start,end,opening,closing,count\n{x.InstitutionId},{x.AccountId},{x.Currency},2026-01-01,2026-02-01,1000,1300,2\nline,booked,kind,amount\nSYNTH_1,2026-01-05,Contribution,500\nSYNTH_2,2026-01-08,Expense,200";
        var cash = Cash.Create(registry,start,end,[a,b,c,d],[Statement(a),Statement(c),Statement(d)]);
        var asset = new Positions.Position("SYNTH_ETF","ETF",1,200,250);
        Positions.Declaration[] declarations = [new(a,[]),new(b,[]),new(c,[asset]),new(d,[])];
        Positions.Statement[] statements = [new(a,end,[]),new(b,end,[]),new(c,end,[asset])];
        using var saved = new MemoryStream();
        Snapshot.Create(cash,declarations,statements).Save(saved);
        saved.Position=0;
        var restored=Snapshot.Load(saved);
        using var report = new MemoryStream();
        restored.ExportReviewJson(report);
        var bytes=report.ToArray();
        var rows=restored.Report.Portfolios;
        Assert.Null(Assert.Single(rows,x=>x.Currency=="BRL").ClosingCashMinorUnits);
        Assert.Equal(0L,Assert.Single(rows,x=>x.Currency=="BRL").PositionsMarkedMinorUnits);
        Assert.Equal(1550L,Assert.Single(rows,x=>x.Currency=="USD").DeclaredCombinedMinorUnits);
        Assert.Null(Assert.Single(rows,x=>x.Currency=="EUR").PositionsMarkedMinorUnits);
        for(DirectoryInfo? dir=new(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
        {
            var path=Path.Combine(dir.FullName,"docs","fixtures","portfolio-combined-review-v1.json");
            if(!File.Exists(path)) continue;
            Assert.Equal(File.ReadAllBytes(path),bytes);
            return;
        }
        output.WriteLine("COMBINED_FIXTURE_BASE64:"+Convert.ToBase64String(bytes));
        Assert.Fail("Versioned fictional combined browser fixture was not found.");
    }
}
