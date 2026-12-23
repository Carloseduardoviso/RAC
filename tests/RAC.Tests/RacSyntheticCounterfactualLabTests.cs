using RAC.Application;
using RAC.Domain;

namespace RAC.Tests;
public sealed class RacSyntheticCounterfactualLabTests
{
    private static readonly DateTimeOffset Start=new(2027,1,1,0,0,0,TimeSpan.Zero);
    private static RacSyntheticCounterfactualLab.Alternative[] Alternatives()=>[
        new("cash","NO_TRADE",1),new("fixed_base","BASELINE",5),new("fixed_trend","TREND_STRENGTH",15)];
    private static RacSyntheticCounterfactualLab.Window[] Windows()=>Enumerable.Range(0,10)
        .Select(i=>new RacSyntheticCounterfactualLab.Window($"window_{i:D2}",Start.AddDays(i),65)).ToArray();
    private static DateTimeOffset End=>Start.AddDays(9).AddMinutes(65);
    private static RacSyntheticCounterfactualLab.Plan Plan()=>RacSyntheticCounterfactualLab.Freeze(
        "SYNTHETIC_ONLY","lab_study","BTCUSDT",Start.AddDays(-1),100,103,Alternatives(),Windows());
    private static RacSyntheticCounterfactualLab.Observation[] Observations(RacSyntheticCounterfactualLab.Window w)
    {
        decimal previous=100m;
        var rows=new List<RacSyntheticCounterfactualLab.Observation>();
        for(int i=0;i<w.CandleCount;i++)
        {
            var t=w.StartUtc.AddMinutes(i);var close=previous+(i%2==0?.3m:-.2m);
            var volume=w.Id=="window_00"?0m:200m;
            var candle=new MarketCandlePoint("BTCUSDT",t,t.AddMinutes(1).AddMilliseconds(-1),previous,
                Math.Max(previous,close)+.1m,Math.Min(previous,close)-.1m,close,volume,volume*previous,100);
            rows.Add(new(candle,candle.CloseUtc));previous=close;
        }
        return rows.ToArray();
    }
    private static RacSyntheticCounterfactualLab.ScenarioBlock[] Blocks(RacSyntheticCounterfactualLab.Plan p)=>p.Windows
        .Select(w=>new RacSyntheticCounterfactualLab.ScenarioBlock(w.Id,p.PlanSha256,Observations(w))).ToArray();
    private static void Safe(RacSyntheticCounterfactualLab.Report r)
    {
        Assert.Equal("USDT",r.Currency);Assert.False(r.OrderPlacementEnabled);Assert.False(r.PromotionAllowed);
        Assert.False(r.PaperModified);Assert.False(r.CausalEffectEstablished);Assert.False(r.ConfidenceCoverageVerified);
        Assert.False(r.IndependentEvidenceAuthenticated);Assert.False(r.RecommendationProvided);
        Assert.False(r.ForecastGenerated);Assert.False(r.SettlementVerified);
    }
    private static void Blocked(RacSyntheticCounterfactualLab.Report r,string finding)
    {
        Assert.Equal("COUNTERFACTUAL_LAB_ABSTAIN",r.Status);Assert.Contains(finding,r.Findings);
        Assert.Empty(r.Rows);Assert.Empty(r.Distributions);Safe(r);
    }

    [Fact]
    public void Complete_frozen_cohort_uses_same_real_shadow_engine_and_cash_baseline()
    {
        var p=Plan();var blocks=Blocks(p);var r=RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks);
        Assert.Equal("DECLARED_COUNTERFACTUAL_LAB_ONLY",r.Status);Safe(r);
        Assert.Equal(90,r.Rows.Count);Assert.Equal(3,r.Distributions.Count);
        Assert.Contains(r.Rows,x=>x.AlternativeId=="fixed_base"&&x.StressCase=="NORMAL_1X"&&x.CompletedTrades>0);
        Assert.Contains(r.Rows,x=>x.AlternativeId=="fixed_base"&&x.StressCase=="LIQUIDITY_2X"&&x.LiquidityBlockedEntries>0);
        foreach(var row in r.Rows)
        {
            var a=p.Alternatives.Single(x=>x.Id==row.AlternativeId);
            var candles=blocks.Single(x=>x.Id==row.BlockId).Observations.Select(x=>x.Candle).ToArray();
            var mult=row.StressCase=="NORMAL_1X"?1m:2m;
            var stress=row.StressCase=="LIQUIDITY_2X";
            var expected=PaperTradeHorizonResearch.TraceSlice(p.Symbol,candles,a.HorizonMinutes,mult,a.EntryGate,stress);
            Assert.Equal(expected.Summary.ReturnPct,row.NetReturnPct);
            Assert.Equal(expected.Summary.ReturnPct,row.DifferenceFromCashPct);
            Assert.Equal(expected.FinalCashUsdt,row.FinalCashUsdt);
            Assert.Equal(expected.Summary.CompletedTrades,row.CompletedTrades);
            Assert.Equal(expected.Summary.LiquidityBlockedEntries,row.LiquidityBlockedEntries);
            Assert.Equal(expected.Summary.PartialEntryFills,row.PartialEntryFills);
            var regime=ResearchMarketRegime.Evaluate(candles.Take(35).Select(c=>new ResearchMarketRegime.Bar(c.High,c.Low,c.Close)).ToArray());
            Assert.Equal(regime.Regime,row.InitialRegime);
        }
        Assert.All(r.Rows.Where(x=>x.AlternativeId=="cash"),x=>{Assert.Equal(0m,x.NetReturnPct);Assert.Equal(100m,x.FinalCashUsdt);Assert.Equal(0,x.CompletedTrades);});
        foreach(var d in r.Distributions)
        {
            Assert.Equal(100,d.Assessment.Replicates);
            Assert.Equal(10,d.Assessment.BlockCount);
            Assert.Equal(30,d.Assessment.ObservationCount);
            Assert.Equal(r.Rows.Where(x=>x.AlternativeId==d.AlternativeId).Average(x=>x.DifferenceFromCashPct),d.Assessment.ObservedMean);
            Assert.False(d.Assessment.CausalEffectEstablished);
            Assert.False(d.Assessment.ConfidenceCoverageVerified);
        }
    }

    [Fact]
    public void Frozen_roster_and_result_are_order_invariant_without_ranking()
    {
        var p=Plan();var reordered=RacSyntheticCounterfactualLab.Freeze("SYNTHETIC_ONLY","lab_study","BTCUSDT",Start.AddDays(-1),
            100,103,Alternatives().Reverse().ToArray(),Windows().Reverse().ToArray());
        Assert.Equal(p.PlanSha256,reordered.PlanSha256);
        var blocks=Blocks(p);var a=RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks);
        var b=RacSyntheticCounterfactualLab.Evaluate(reordered,p.PlanSha256,End,blocks.Reverse().ToArray());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);Assert.Equal(a.Rows.ToArray(),b.Rows.ToArray());
        Assert.Equal(a.Distributions.ToArray(),b.Distributions.ToArray());Safe(b);
    }

    [Fact]
    public void Missing_duplicate_or_mismatched_blocks_withhold_entire_cohort()
    {
        var p=Plan();var blocks=Blocks(p);
        Blocked(RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks.Skip(1).ToArray()),"BLOCK_COVERAGE_INCOMPLETE");
        blocks[1]=blocks[0];
        Blocked(RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks),"BLOCK_COVERAGE_INCOMPLETE");
        blocks=Blocks(p);blocks[0]=blocks[0] with{PlanSha256=new string('A',64)};
        Blocked(RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks),"BLOCK_COMMITMENT_MISMATCH");
    }

    [Fact]
    public void Future_or_late_available_candle_does_not_enter_decision_replay()
    {
        var p=Plan();var blocks=Blocks(p);var obs=blocks[0].Observations.ToArray();
        obs[34]=obs[34] with{AvailableUtc=obs[34].Candle.CloseUtc.AddMilliseconds(1)};
        blocks[0]=blocks[0] with{Observations=obs};
        Blocked(RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks),"POINT_IN_TIME_EVIDENCE_INVALID");
        blocks=Blocks(p);obs=blocks[0].Observations.ToArray();
        obs[34]=obs[34] with{AvailableUtc=End.AddDays(1)};
        blocks[0]=blocks[0] with{Observations=obs};
        Blocked(RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks),"POINT_IN_TIME_EVIDENCE_INVALID");
    }

    [Fact]
    public void Gaps_ordering_and_unfinished_window_abstain()
    {
        var p=Plan();var blocks=Blocks(p);
        Blocked(RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End.AddHours(-1),blocks),"WINDOW_NOT_COMPLETE");
        var obs=blocks[0].Observations.ToArray();obs[34]=obs[33];blocks[0]=blocks[0] with{Observations=obs};
        Blocked(RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks),"POINT_IN_TIME_EVIDENCE_INVALID");
    }

    [Fact]
    public void Regime_is_fixed_to_first_decision_prefix_not_later_outcomes()
    {
        var p=Plan();var blocks=Blocks(p);var a=RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks);
        var changed=blocks[0].Observations.Select((x,i)=>i<35?x:x with{
            Candle=x.Candle with{Open=x.Candle.Open*.9m,Close=x.Candle.Close*.9m,High=x.Candle.High*.9m,Low=x.Candle.Low*.9m}
        }).ToArray();
        blocks[0]=blocks[0] with{Observations=changed};
        var b=RacSyntheticCounterfactualLab.Evaluate(p,p.PlanSha256,End,blocks);
        Assert.Equal("DECLARED_COUNTERFACTUAL_LAB_ONLY",b.Status);
        Assert.NotEqual(a.EvidenceSha256,b.EvidenceSha256);
        Assert.Equal(a.Rows.Where(x=>x.BlockId=="window_00").Select(x=>x.InitialRegime),
            b.Rows.Where(x=>x.BlockId=="window_00").Select(x=>x.InitialRegime));Safe(b);
    }

    [Fact]
    public void No_post_hoc_changes_or_overlapping_windows_and_no_cash_omission()
    {
        var p=Plan();
        Assert.Throws<ArgumentException>(()=>RacSyntheticCounterfactualLab.Evaluate(p with{Seed=999},p.PlanSha256,End,Blocks(p)));
        Assert.Throws<ArgumentException>(()=>RacSyntheticCounterfactualLab.Freeze("SYNTHETIC_ONLY","lab_study","BTCUSDT",Start,100,103,Alternatives(),Windows()));
        Assert.Throws<ArgumentException>(()=>RacSyntheticCounterfactualLab.Freeze("LIVE","lab_study","BTCUSDT",Start.AddDays(-1),100,103,Alternatives(),Windows()));
        Assert.Throws<ArgumentException>(()=>RacSyntheticCounterfactualLab.Freeze("SYNTHETIC_ONLY","lab_study","BTCUSDT",Start.AddDays(-1),100,103,Alternatives().Skip(1).ToArray(),Windows()));
        var windows=Windows();windows[1]=windows[1] with{StartUtc=Start.AddMinutes(1)};
        Assert.Throws<ArgumentException>(()=>RacSyntheticCounterfactualLab.Freeze("SYNTHETIC_ONLY","lab_study","BTCUSDT",Start.AddDays(-1),100,103,Alternatives(),windows));
    }
}
