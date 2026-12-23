using System.Security.Cryptography;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

/// <summary>Pure, bounded synthetic comparisons of declared alternatives. No inference,
/// recommendation, settlement, order, or policy authority is available through this lab.</summary>
public static class RacSyntheticCounterfactualLab
{
    public sealed record Alternative(string Id,string EntryGate,int HorizonMinutes);
    public sealed record Window(string Id,DateTimeOffset StartUtc,int CandleCount)
    {
        public DateTimeOffset EndUtc=>StartUtc.AddMinutes(CandleCount);
    }
    public sealed record Plan(string Mode,string StudyId,string Symbol,DateTimeOffset FrozenUtc,
        int Replicates,uint Seed,IReadOnlyList<Alternative> Alternatives,IReadOnlyList<Window> Windows,
        string PlanSha256);
    public sealed record Observation(MarketCandlePoint Candle,DateTimeOffset AvailableUtc);
    public sealed record ScenarioBlock(string Id,string PlanSha256,IReadOnlyList<Observation> Observations);
    public sealed record Row(string BlockId,string AlternativeId,string StressCase,string InitialRegime,
        decimal FinalCashUsdt,decimal NetReturnPct,decimal DifferenceFromCashPct,
        int CompletedTrades,int LiquidityBlockedEntries,int PartialEntryFills,string TraceSha256);
    public sealed record Distribution(string AlternativeId,RacBlockResampling.Assessment Assessment);
    public sealed record Report(string Status,string PlanSha256,string? EvidenceSha256,
        IReadOnlyList<string> Findings,IReadOnlyList<Row> Rows,IReadOnlyList<Distribution> Distributions)
    {
        public string Currency=>"USDT";
        public bool OrderPlacementEnabled=>false;
        public bool PromotionAllowed=>false;
        public bool PaperModified=>false;
        public bool CausalEffectEstablished=>false;
        public bool ConfidenceCoverageVerified=>false;
        public bool IndependentEvidenceAuthenticated=>false;
        public bool RecommendationProvided=>false;
        public bool ForecastGenerated=>false;
        public bool SettlementVerified=>false;
    }

    private static readonly (string Id,decimal Cost,bool Liquidity)[] StressCases=
        [("NORMAL_1X",1m,false),("COST_2X",2m,false),("LIQUIDITY_2X",2m,true)];

    public static Plan Freeze(string mode,string studyId,string symbol,DateTimeOffset frozenUtc,
        int replicates,uint seed,IReadOnlyList<Alternative> alternatives,IReadOnlyList<Window> windows)
    {
        if(mode!="SYNTHETIC_ONLY"||!Id(studyId)||string.IsNullOrEmpty(symbol)||
            !RacMarketSymbols.IsSupported(symbol)||frozenUtc==default||
            replicates is <100 or >500||seed==0||alternatives is null||windows is null||
            alternatives.Count is <2 or >4||windows.Count is <10 or >20)
            throw new ArgumentException("Invalid synthetic counterfactual plan.");
        var a=alternatives.Take(5).ToArray();
        var w=windows.Take(21).ToArray();
        if(a.Length!=alternatives.Count||w.Length!=windows.Count||
            a.Any(x=>x is null||!Id(x.Id)||x.EntryGate is not ("BASELINE" or "TREND_STRENGTH" or
                "ATR_COST" or "TREND_AND_ATR" or "NO_TRADE")||
                x.HorizonMinutes is not (1 or 5 or 15 or 30)||
                x.EntryGate=="NO_TRADE"&&x.HorizonMinutes!=1)||
            a.Count(x=>x.EntryGate=="NO_TRADE")!=1||
            a.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=a.Length||
            a.Select(x=>(x.EntryGate,x.HorizonMinutes)).Distinct().Count()!=a.Length||
            w.Any(x=>x is null||!Id(x.Id)||x.CandleCount is <45 or >180||
                x.StartUtc==default||x.StartUtc.UtcTicks%TimeSpan.TicksPerMinute!=0||
                x.StartUtc> DateTimeOffset.MaxValue.AddMinutes(-180)||x.StartUtc<=frozenUtc)||
            w.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=w.Length)
            throw new ArgumentException("Invalid or duplicate alternatives or windows.");
        var chronological=w.OrderBy(x=>x.StartUtc).ToArray();
        if(chronological.Zip(chronological.Skip(1),(left,right)=>left.EndUtc>right.StartUtc).Any(x=>x)||
            chronological[^1].EndUtc-frozenUtc>TimeSpan.FromDays(366))
            throw new ArgumentException("Overlapping or out-of-range windows.");
        var aa=Array.AsReadOnly(a.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray());
        var ww=Array.AsReadOnly(w.OrderBy(x=>x.Id,StringComparer.Ordinal)
            .Select(x=>x with{StartUtc=x.StartUtc.ToUniversalTime()}).ToArray());
        var utc=frozenUtc.ToUniversalTime();
        return new(mode,studyId,symbol,utc,replicates,seed,aa,ww,
            Hash(new{Schema="RAC_COUNTERFACTUAL_PLAN_V1",Mode=mode,StudyId=studyId,Symbol=symbol,
                FrozenUtc=utc,Replicates=replicates,Seed=seed,Alternatives=aa,Windows=ww,StressCases=StressCases.Select(x=>new{x.Id,x.Cost,x.Liquidity})}));
    }

    public static Report Evaluate(Plan plan,string expectedPlanSha256,DateTimeOffset asOf,
        IReadOnlyList<ScenarioBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var p=Freeze(plan.Mode,plan.StudyId,plan.Symbol,plan.FrozenUtc,plan.Replicates,plan.Seed,plan.Alternatives,plan.Windows);
        if(p.PlanSha256!=plan.PlanSha256||p.PlanSha256!=expectedPlanSha256)
            throw new ArgumentException("Frozen counterfactual commitment mismatch.");
        Report Blocked(string reason)=>new("COUNTERFACTUAL_LAB_ABSTAIN",p.PlanSha256,null,
            Array.AsReadOnly(new[]{reason}),[],[]);
        var end=p.Windows.Max(x=>x.EndUtc);
        if(asOf<end)return Blocked("WINDOW_NOT_COMPLETE");
        if(blocks is null||blocks.Count!=p.Windows.Count)return Blocked("BLOCK_COVERAGE_INCOMPLETE");
        var supplied=blocks.Take(21).ToArray();
        if(supplied.Length!=p.Windows.Count||supplied.Any(x=>x is null||!Id(x.Id))||
            supplied.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=supplied.Length||
            !supplied.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal).SetEquals(p.Windows.Select(x=>x.Id)))
            return Blocked("BLOCK_COVERAGE_INCOMPLETE");
        if(supplied.Any(x=>x.PlanSha256!=p.PlanSha256))return Blocked("BLOCK_COMMITMENT_MISMATCH");

        // Validate and snapshot the entire family before running any replay.
        var snapshots=new Dictionary<string,Observation[]>(StringComparer.Ordinal);
        foreach(var window in p.Windows)
        {
            var input=supplied.Single(x=>x.Id==window.Id).Observations;
            if(input is null||input.Count!=window.CandleCount)return Blocked("POINT_IN_TIME_EVIDENCE_INVALID");
            var obs=input.Take(window.CandleCount+1).ToArray();
            if(obs.Length!=window.CandleCount)return Blocked("POINT_IN_TIME_EVIDENCE_INVALID");
            for(int i=0;i<obs.Length;i++)
            {
                var o=obs[i];
                var t=window.StartUtc.AddMinutes(i);
                if(o is null||o.Candle is null||!Valid(o.Candle,p.Symbol,t)||
                    o.AvailableUtc!=o.Candle.CloseUtc||o.AvailableUtc>asOf)
                    return Blocked("POINT_IN_TIME_EVIDENCE_INVALID");
                obs[i]=o with{AvailableUtc=o.AvailableUtc.ToUniversalTime(),Candle=o.Candle with{
                    OpenUtc=o.Candle.OpenUtc.ToUniversalTime(),CloseUtc=o.Candle.CloseUtc.ToUniversalTime()}};
            }
            snapshots.Add(window.Id,obs);
        }

        try
        {
            var rows=new List<Row>();
            foreach(var window in p.Windows)
            {
                var candles=snapshots[window.Id].Select(o=>o.Candle).ToArray();
                var regime=ResearchMarketRegime.Evaluate(candles.Take(35)
                    .Select(c=>new ResearchMarketRegime.Bar(c.High,c.Low,c.Close)).ToArray()).Regime;
                foreach(var alternative in p.Alternatives)
                foreach(var stress in StressCases)
                {
                    var trace=PaperTradeHorizonResearch.TraceSlice(p.Symbol,candles,alternative.HorizonMinutes,
                        stress.Cost,alternative.EntryGate,stress.Liquidity);
                    if(!Reconciled(trace,p.Symbol,candles.Length,alternative.HorizonMinutes)||
                        alternative.EntryGate=="NO_TRADE"&&(trace.FinalCashUsdt!=100m||trace.Summary.ReturnPct!=0m||
                            trace.Summary.CompletedTrades!=0))
                        return Blocked("REPLAY_NOT_RECONCILED");
                    var summary=trace.Summary;
                    rows.Add(new(window.Id,alternative.Id,stress.Id,regime,trace.FinalCashUsdt!.Value,
                        summary.ReturnPct,summary.ReturnPct,summary.CompletedTrades,
                        summary.LiquidityBlockedEntries,summary.PartialEntryFills,Hash(trace)));
                }
            }
            var evidence=Hash(new{Schema="RAC_COUNTERFACTUAL_EVIDENCE_V1",p.PlanSha256,
                Blocks=p.Windows.Select(w=>new{w.Id,Observations=snapshots[w.Id]}),Rows=rows});
            var distributions=new List<Distribution>();
            foreach(var alt in p.Alternatives)
            {
                var resampling=new RacBlockResampling.ResamplingPlan(p.StudyId,alt.Id,3,p.Replicates,p.Seed,
                    p.FrozenUtc,end,p.Windows.Select(w=>w.Id).ToArray());
                var resamplingHash=RacBlockResampling.CreatePlanHash(resampling);
                var evidenceBlocks=p.Windows.Select(w=>
                {
                    var paired=rows.Where(x=>x.BlockId==w.Id&&x.AlternativeId==alt.Id).ToArray();
                    return new RacBlockResampling.Block(w.Id,resamplingHash,
                        Hash(new{evidence,w.Id,AlternativeId=alt.Id,Rows=paired}),w.EndUtc,
                        paired.Select(x=>x.DifferenceFromCashPct).ToArray());
                }).ToArray();
                distributions.Add(new(alt.Id,RacBlockResampling.Analyze(resampling,evidenceBlocks,asOf)));
            }
            return new("DECLARED_COUNTERFACTUAL_LAB_ONLY",p.PlanSha256,evidence,[],
                Array.AsReadOnly(rows.ToArray()),Array.AsReadOnly(distributions.ToArray()));
        }
        catch(ArgumentException){return Blocked("REPLAY_NOT_RECONCILED");}
        catch(ArithmeticException){return Blocked("REPLAY_NOT_RECONCILED");}
    }

    private static bool Valid(MarketCandlePoint c,string symbol,DateTimeOffset start)=>
        c.Symbol==symbol&&c.OpenUtc==start&&c.CloseUtc==start.AddMinutes(1).AddMilliseconds(-1)&&
        c.Low is >=0.000001m and <=100_000_000m&&c.High>=c.Low&&c.High<=100_000_000m&&
        c.Open>=c.Low&&c.Open<=c.High&&c.Close>=c.Low&&c.Close<=c.High&&
        c.Volume is >=0m and <=1_000_000_000_000m&&c.QuoteVolume is >=0m and <=1_000_000_000_000m&&
        c.Trades is >=0 and <=1_000_000_000;

    private static bool Reconciled(PaperTradeHorizonResearch.TraceReport trace,string symbol,int n,int horizon)
    {
        if(trace.Summary.Status!="COMPLETE"||trace.Summary.Candles!=n||trace.Summary.HorizonMinutes!=horizon||
            trace.FinalCashUsdt is null or <0m||trace.InitialCashUsdt!=100m||
            trace.Summary.CompletedTrades<0||trace.Fills.Count!=trace.Summary.CompletedTrades*2||
            trace.Summary.ReturnPct!=Math.Round((trace.FinalCashUsdt.Value/100m-1m)*100m,4))
            return false;
        decimal cash=100m,quantity=0m;
        for(int i=0;i<trace.Fills.Count;i++)
        {
            var fill=trace.Fills[i];
            if(fill.Sequence!=i+1||fill.Symbol!=symbol||fill.CandleIndex<0||fill.CandleIndex>=n||
                fill.CashBeforeUsdt!=cash||fill.CashAfterUsdt<0m||fill.Quantity<=0m||
                (i%2==0?fill.Side!="BUY"||fill.CashAfterUsdt>cash:
                    fill.Side!="SELL"||fill.Quantity!=quantity||fill.CashAfterUsdt<cash))
                return false;
            quantity=i%2==0?fill.Quantity:0m;
            cash=fill.CashAfterUsdt;
        }
        return cash==trace.FinalCashUsdt.Value&&quantity==0m;
    }

    private static bool Id(string? value)=>value is {Length:>0 and <=96}&&value[0] is >= 'a' and <= 'z'&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static string Hash<T>(T item)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
}
