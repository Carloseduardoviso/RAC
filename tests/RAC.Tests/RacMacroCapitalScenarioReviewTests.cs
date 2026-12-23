using RAC.Application;
using RAC.Domain;
using System.Text.Json;

namespace RAC.Tests;
public sealed class RacMacroCapitalScenarioReviewTests
{
    private static readonly DateTimeOffset AsOf=new(2027,2,10,12,0,0,TimeSpan.Zero);
    private static readonly DateOnly January=new(2027,1,1);
    private static readonly string HashA=new('A',64),HashB=new('B',64),HashC=new('C',64);
    private static readonly RacMacroVintageSnapshot.Series Inflation=new("sim_inflation","sim_br","INFLATION","PERCENT","MONTHLY","NSA","sim_macro_a");
    private static readonly RacMacroVintageSnapshot.Series Rate=new("sim_rate","sim_other","INTEREST_RATE","PERCENT","MONTHLY","NSA","sim_macro_b");
    private static PaperAccount Account()=>new(){Id=1,CashBrl=101.78m,LastEquityBrl=101.78m,
        TotalContributionsBrl=100m,DailyStartEquityBrl=100m,PeakEquityBrl=101.78m,UpdatedUtc=AsOf,
        CurrentDayUtc=DateOnly.FromDateTime(AsOf.UtcDateTime),NextContributionUtc=AsOf.AddDays(30)};
    private static PaperFill[] Fills()=>[
        new(){Id=1,Symbol="BTCUSDT",Side="BUY",Reason="synthetic",Quantity=1m,PriceBrl=10m,FeeBrl=.10m,ExecutedUtc=AsOf.AddMinutes(-10),SignalClosedUtc=AsOf.AddMinutes(-11)},
        new(){Id=2,Symbol="BTCUSDT",Side="SELL",Reason="synthetic",Quantity=1m,PriceBrl=12m,FeeBrl=.12m,RealizedPnlBrl=1.78m,ExecutedUtc=AsOf.AddMinutes(-5),SignalClosedUtc=AsOf.AddMinutes(-6)}];
    private static RacTreasuryAccount Treasury(PaperAccount a)=>new("paper","account","BRL",a.CashBrl,a.CashBrl,AsOf);
    private static RacCapitalReinvestmentPlanning.Policy Policy()=>new(true,100m,101m,true);
    private static RacCapitalReinvestmentPlanning.ProjectionRequest Projection()=>new("goal","portfolio",3m,
        new DateOnly(2027,3,1),2,1m,[new("negative",-.2m,.02m,.01m),new("positive",.1m,.03m,.01m)]);
    private static RacMacroVintageSnapshot.Requirement[] Requirements()=>[new(Inflation,January,1),new(Rate,January,1)];
    private static RacMacroVintageSnapshot.Vintage[] Vintages()=>[
        new(Inflation,January,1,.8m,AsOf.AddDays(-4),AsOf.AddDays(-3),HashA),
        new(Rate,January,1,9.5m,AsOf.AddDays(-5),AsOf.AddDays(-4),HashB)];
    private static RacMacroCapitalScenarioReview.Request Request()=>new("SYNTHETIC_ONLY",AsOf,5,90,
        ["sim_macro_a","sim_macro_b"],Requirements(),Vintages(),Projection());
    private static RacMacroCapitalScenarioReview.Result Evaluate(RacMacroCapitalScenarioReview.Request req,
        PaperAccount? account=null,RacCapitalReinvestmentPlanning.Policy? policy=null,PaperFill[]? fills=null)
    {
        var a=account??Account();
        return RacMacroCapitalScenarioReview.Evaluate(req,a,fills??Fills(),[],Treasury(a),[],policy??Policy());
    }
    private static void Safe(RacMacroCapitalScenarioReview.Result r)
    {
        Assert.False(r.TradingAuthorized);Assert.False(r.TransferAuthorized);Assert.False(r.RiskIncreaseAuthorized);
        Assert.False(r.ParametersChanged);Assert.False(r.ForecastGenerated);Assert.False(r.MacroSourceAuthenticated);
        Assert.False(r.RecommendationProvided);Assert.False(r.ReturnGuaranteed);
    }
    private static void Abstains(RacMacroCapitalScenarioReview.Result r,string finding)
    {
        Assert.NotEqual("DECLARED_CAPITAL_SCENARIO_CONTEXT_ONLY",r.Status);
        Assert.Contains(finding,r.Findings);Assert.Empty(r.MacroContext);Assert.Null(r.HypotheticalProjection);Safe(r);
    }

    [Fact]
    public void Existing_capital_projection_is_unchanged_and_macro_history_remains_separate()
    {
        var a=Account();var req=Request();var input=JsonSerializer.Serialize(new{Account=a,Projection=req.Projection});
        var old=RacCapitalReinvestmentPlanning.Evaluate(a,Fills(),[],Treasury(a),[],Policy(),AsOf,TimeSpan.FromMinutes(5),req.Projection);
        Assert.Equal("RESEARCH_PLANNING_ONLY",old.Status);
        var r=Evaluate(req,a);
        Assert.Equal("DECLARED_CAPITAL_SCENARIO_CONTEXT_ONLY",r.Status);
        Assert.Equal(old.Status,r.CapitalStatus);Assert.Equal(old.EvidenceSha256,r.CapitalEvidenceSha256);
        Assert.Equal(JsonSerializer.Serialize(old.HypotheticalProjection),JsonSerializer.Serialize(r.HypotheticalProjection));
        Assert.Equal(2,r.MacroContext.Count);
        Assert.Equal(.8m,r.MacroContext.Single(x=>x.Series.Indicator=="INFLATION").Value);
        Assert.Equal(9.5m,r.MacroContext.Single(x=>x.Series.Indicator=="INTEREST_RATE").Value);
        Assert.Equal(64,r.MacroEvidenceSha256!.Length);Assert.Equal(64,r.EvidenceSha256.Length);
        Assert.Equal(input,JsonSerializer.Serialize(new{Account=a,Projection=req.Projection}));Safe(r);
    }

    [Fact]
    public void Different_known_macro_values_change_evidence_not_capital_projection_or_inputs()
    {
        var req=Request();var a=Evaluate(req);
        var values=Vintages();values[0]=values[0] with{Value=7.2m,SourceSha256=HashC};
        var b=Evaluate(req with{MacroVintages=values});
        Assert.Equal(a.Status,b.Status);Assert.Equal(a.CapitalEvidenceSha256,b.CapitalEvidenceSha256);
        Assert.NotEqual(a.MacroEvidenceSha256,b.MacroEvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,b.EvidenceSha256);
        Assert.Equal(JsonSerializer.Serialize(a.HypotheticalProjection),JsonSerializer.Serialize(b.HypotheticalProjection));
        Safe(b);
    }

    [Fact]
    public void Future_macro_revision_does_not_influence_context_or_combined_evidence()
    {
        var req=Request();var a=Evaluate(req);
        var future=Vintages()[0] with{Revision=2,Value=999m,PublishedUtc=AsOf.AddSeconds(1),AvailableUtc=AsOf.AddSeconds(2)};
        var b=Evaluate(req with{MacroVintages=Vintages().Append(future).Reverse().ToArray()});
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);Assert.Equal(a.MacroContext.ToArray(),b.MacroContext.ToArray());
        Safe(b);
    }

    [Fact]
    public void Missing_or_conflicting_macro_rows_withhold_combined_report()
    {
        var req=Request();
        Abstains(Evaluate(req with{MacroVintages=[Vintages()[0]]}),"MACRO_INCOMPLETE");
        Abstains(Evaluate(req with{MacroVintages=Vintages().Append(Vintages()[0] with{Value=2m}).ToArray()}),"MACRO_INCOMPLETE");
    }

    [Fact]
    public void Recently_released_old_reference_period_does_not_pass_freshness()
    {
        var req=Request();var old=new DateOnly(2026,9,1);
        var rows=Vintages();rows[0]=rows[0] with{PeriodStart=old};
        Abstains(Evaluate(req with{MacroRequirements=[new(Inflation,old,1),new(Rate,January,1)],MacroVintages=rows}),"MACRO_STALE");
    }

    [Fact]
    public void Existing_capital_veto_and_stale_inputs_cannot_be_overridden_by_macro_context()
    {
        var req=Request();var locked=Account();locked.RiskLocked=true;
        var r=Evaluate(req,locked);Assert.Equal("RISK_BLOCKED",r.CapitalStatus);
        Abstains(r,"CAPITAL_PRECONDITIONS_BLOCKED");
        r=Evaluate(req,policy:Policy() with{OptIn=false});Assert.Equal("REINVESTMENT_OPT_OUT",r.CapitalStatus);
        Abstains(r,"CAPITAL_PRECONDITIONS_BLOCKED");
        var stale=Account();stale.UpdatedUtc=AsOf.AddMinutes(-6);
        r=Evaluate(req,stale);Assert.Equal("CAPITAL_EVIDENCE_STALE",r.CapitalStatus);
        Abstains(r,"CAPITAL_PRECONDITIONS_BLOCKED");
    }

    [Fact]
    public void Macro_incomplete_does_not_hide_independent_capital_veto()
    {
        var req=Request() with{MacroVintages=[]};
        var r=Evaluate(req,policy:Policy() with{IndependentRiskReviewApproved=false});
        Assert.Equal("RISK_REVIEW_REQUIRED",r.CapitalStatus);
        Abstains(r,"CAPITAL_PRECONDITIONS_BLOCKED");Assert.Contains("MACRO_INCOMPLETE",r.Findings);
    }

    [Fact]
    public void Declared_source_scope_and_minimum_macro_requirements_fail_closed()
    {
        var req=Request();
        Assert.Throws<ArgumentException>(()=>Evaluate(req with{Mode="LIVE"}));
        Assert.Throws<ArgumentException>(()=>Evaluate(req with{AllowedDeclaredSourceIds=["sim_macro_a"]}));
        Assert.Throws<ArgumentException>(()=>Evaluate(req with{MacroRequirements=[new(Inflation,January,1)]}));
        Assert.Throws<ArgumentException>(()=>Evaluate(req with{AllowedDeclaredSourceIds=["sim_macro_a","sim_macro_b","sim_macro_a"]}));
    }
}
