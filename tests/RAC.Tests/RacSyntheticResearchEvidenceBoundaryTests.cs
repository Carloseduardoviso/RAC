using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;
using Receipt=RAC.Application.RacSyntheticRemediationReceipt;
using Bench=RAC.Application.RacSyntheticPortfolioBenchmark;
using History=RAC.Application.RacSyntheticStrategyHistorySummary;
using Audit=RAC.Application.RacSyntheticKnowledgeReferenceAudit;

namespace RAC.Tests;

public sealed class RacSyntheticResearchEvidenceBoundaryTests
{
    private static readonly DateTimeOffset At=new(2026,12,1,12,0,0,TimeSpan.Zero);
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static string Hash(string value)=>Hash(Encoding.UTF8.GetBytes(value));

    [Fact]
    public void Stage_19_22_fictional_document_recovery_produces_observed_receipt_without_authority()
    {
        using var fixture=new MemoryStream();
        byte[] original=Encoding.UTF8.GetBytes("example-v1"),candidate=Encoding.UTF8.GetBytes("example-v2");
        byte[] independent=Encoding.UTF8.GetBytes("separate-document");
        fixture.Write(original);
        var before=Hash(fixture.ToArray());
        var plan=new Receipt.Plan("fixture-doc","fixture-review",Receipt.FixtureKind.RestoreFixtureState,
            At,At.AddHours(2),TimeSpan.FromMinutes(30),At.AddMinutes(1),Hash("fictional-approval-reference"),
            Hash("fictional-history-reference"),true,null,before,Hash(candidate),before,
            "fixture-other",Hash(independent));
        var sealedPlan=Receipt.Seal(plan);
        fixture.SetLength(0);fixture.Position=0;fixture.Write(candidate);
        var changed=Hash(fixture.ToArray());
        fixture.SetLength(0);fixture.Position=0;fixture.Write(original);
        var restored=Hash(fixture.ToArray());
        Assert.NotEqual(before,changed);
        Assert.Equal(before,restored);
        var transcript=new Receipt.Transcript("fixture-attempt",sealedPlan.PlanSha256,plan.FixtureId,plan.ActionId,
            plan.Kind,At.AddMinutes(5),At.AddMinutes(10),before,changed,changed,restored,plan.UnaffectedFixtureId,
            Hash(independent),Hash(independent),false);
        var result=Receipt.Inspect(sealedPlan,transcript);
        Assert.Equal("DECLARED_FIXTURE_REHEARSAL_ONLY",result.Status);
        Assert.False(result.OperationalRollbackVerified);
        Assert.False(result.ActionAuthorized);
        Assert.False(result.ExecutionAuthorized);
    }

    private static Bench.Plan Plan(DateTimeOffset start,decimal capital=100m)=>Bench.Freeze("SYNTHETIC_ONLY",
        start.AddDays(-1),start,start.AddDays(5),capital,.01m,
        [new("demo-a","CHAMPION"),new("demo-b","CHALLENGER"),new("demo-cash","BENCHMARK")]);
    private static Bench.Portfolio[] EmptyLedgers(Bench.Plan p)=>p.Roster.Select(x=>new Bench.Portfolio(x.Id,p.PlanSha256,[],[])).ToArray();
    private static Bench.Report Evaluate(Bench.Plan p)=>Bench.Evaluate(p,p.PlanSha256,p.EndUtc,EmptyLedgers(p),[]);

    [Fact]
    public void Stage_21_07_independent_fictional_cash_only_windows_do_not_inherit_results()
    {
        var first=Plan(At);var second=Plan(At.AddDays(10));
        var a=Evaluate(first);var b=Evaluate(second);
        Assert.Equal("DECLARED_BENCHMARK_ONLY",a.Status);
        Assert.Equal("DECLARED_BENCHMARK_ONLY",b.Status);
        Assert.All(a.Rows,x=>Assert.Equal(100m,x.EquityBrl));
        Assert.All(b.Rows,x=>Assert.Equal(100m,x.EquityBrl));
        Assert.NotEqual(first.PlanSha256,second.PlanSha256);
        Assert.NotEqual(a.EvidenceSha256,b.EvidenceSha256);
        Assert.False(a.TradingAuthorized);Assert.False(b.PromotionAuthorized);
    }

    [Fact]
    public void Stage_29_02_declared_roster_cannot_reuse_another_research_plan()
    {
        var a=Plan(At);var b=Plan(At.AddDays(10),200m);
        var stale=Bench.Evaluate(b,b.PlanSha256,b.EndUtc,EmptyLedgers(a),[]);
        Assert.Empty(stale.Rows);
        Assert.Contains("PORTFOLIO_COMMITMENT_MISMATCH",stale.Findings);
        var report=Evaluate(b);
        Assert.True(report.IndependentFamilyReviewRequired);
        Assert.False(report.IndependentEvidenceAuthenticated);
        Assert.False(report.StrategyValidated);
        Assert.False(report.PromotionAuthorized);
    }

    [Fact]
    public void Stage_23_13_version_catalog_can_reference_exact_prior_document_without_combining_strategies()
    {
        var day=new DateOnly(2026,12,1);
        History.Entry[] entries=[new("DEMO-A",1,day,"RESEARCH",null),
            new("DEMO-A",2,day.AddDays(1),"TRAINING",null),new("DEMO-B",1,day,"RESEARCH",null)];
        var history=History.Summarize(entries);
        Assert.Equal(3,history.EntryCount);
        Assert.False(history.StateChanged);
        var sources=entries.Select(e=>new Audit.Source(e.SeriesId.ToLowerInvariant(),e.Version,e.RecordedOn,
            Hash(JsonSerializer.SerializeToUtf8Bytes(e)))).ToArray();
        var review=new Audit.Review("demo-review","demo-a",1,day.AddDays(2),"ACCEPTED_DECLARATION");
        var reference=new Audit.Reference("demo-reference",review.Id,day.AddDays(3),"SUMMARY_REFERENCE");
        var result=Audit.Inspect("SYNTHETIC_ONLY",day.AddDays(5),sources,[review],[reference]);
        var row=Assert.Single(result.Rows);
        Assert.True(row.Consistent);
        Assert.Equal(1,row.SourceVersion);
        Assert.False(result.ExecutionAuthorized);
        var missing=Audit.Inspect("SYNTHETIC_ONLY",day.AddDays(5),sources.Where(s=>s.Version!=1||s.Id!="demo-a").ToArray(),[review],[reference]);
        Assert.Contains("SOURCE_VERSION_MISSING",Assert.Single(missing.Rows).Findings);
    }

    [Fact]
    public void Stage_23_19_retrospective_calibration_refuses_missing_historical_outcomes()
    {
        var rows=Enumerable.Range(0,40).Select(i=>new ResearchForecastCalibration.Observation(
            At.AddDays(-80+i),At.AddDays(-79+i),i%2==0?.9m:.1m,i%2==0,true,true)).ToArray();
        var complete=ResearchForecastCalibration.Evaluate(rows,.5m,At);
        Assert.Equal(40,complete.Samples);
        Assert.NotNull(complete.BrierScore);
        var incomplete=ResearchForecastCalibration.Evaluate(rows.Take(29).ToArray(),.5m,At);
        Assert.Contains("INSUFFICIENT_OUT_OF_SAMPLE_OBSERVATIONS",incomplete.Reasons);
        Assert.Null(incomplete.BrierScore);
        Assert.False(complete.TradingAuthorized);
        Assert.False(incomplete.TradingAuthorized);
    }
}
