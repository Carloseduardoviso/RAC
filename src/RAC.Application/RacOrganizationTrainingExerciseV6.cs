using System.Collections;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Domain;
using ExerciseCase=RAC.Application.RacOrganizationTrainingExercise.ExerciseCase;
using Module=RAC.Application.RacOrganizationTrainingExercise.Module;

namespace RAC.Application;

// V6 deterministic synthetic policy exercises for capital and liquidity modules.
// No actual agent practice, access, portfolio, order, recommendation, or authority.
public static class RacOrganizationTrainingExerciseV6
{
    private const string Schema="RAC_TRAINING_EXERCISE_V6";
    private static readonly DateTimeOffset Epoch=new(2026,1,1,0,0,0,TimeSpan.Zero);

    public sealed record Report(string Version,string Mode,string PlanId,string PlanStatus,IReadOnlyList<Module> Modules,
        string InputSha256,string ResultSha256,string EvidenceSha256)
    {
        public bool AgentExecutionVerified=>false;
        public bool TrainingApproved=>false;
        public bool CertificationAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Run(RacOrganizationTrainingPolicy.Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var canonical=RacOrganizationTrainingPolicy.Create(plan.MemberId,plan.Role);
        if(plan.RequiredModules is null||plan.PlanId!=canonical.PlanId||plan.Status!=canonical.Status||
            !plan.RequiredModules.SequenceEqual(canonical.RequiredModules,StringComparer.Ordinal))
            throw new ArgumentException("Invalid canonical exercise plan.",nameof(plan));
        var modules=canonical.RequiredModules.Select(id=>{
            ExerciseCase[] cases=id switch{
                "ADVISORY_ONLY_CAPACITY"=>CapitalCases(),
                "LEDGER_RECONCILIATION"=>LedgerCases(),
                "LIQUIDITY_EVIDENCE"=>DepthCases(),
                "COST_RECONCILIATION"=>CostCases(),
                _=>[]
            };
            return new Module(id,cases.Length==0?"NOT_VERIFIED":
                cases.All(x=>x.MatchesExpected)?"SIMULATED_POLICY_CASES":"SIMULATED_POLICY_MISMATCH",Array.AsReadOnly(cases));
        }).ToArray();
        var input=Hash(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema,canonical.PlanId,canonical.MemberId,canonical.Role,canonical.Status,
            Modules=modules.Select(x=>new{x.ModuleId,Cases=x.Cases.Select(c=>new{c.Id,c.InputJson,c.Expected})})
        }));
        var result=Hash(JsonSerializer.SerializeToUtf8Bytes(modules));
        return new(Schema,"EXERCISE_SIMULATION_ONLY",canonical.PlanId,canonical.Status,Array.AsReadOnly(modules),
            input,result,Hash(Encoding.UTF8.GetBytes(Schema+"|"+input+"|"+result)));
    }

    public static bool Verify(RacOrganizationTrainingPolicy.Plan plan,Report? candidate)
    {
        if(candidate is null||candidate.Modules is null)return false;
        Report expected;
        try{expected=Run(plan);}
        catch(ArgumentException){return false;}
        if(candidate.Version!=expected.Version||candidate.Mode!=expected.Mode||candidate.PlanId!=expected.PlanId||
            candidate.PlanStatus!=expected.PlanStatus||candidate.InputSha256!=expected.InputSha256||
            candidate.ResultSha256!=expected.ResultSha256||candidate.EvidenceSha256!=expected.EvidenceSha256||
            candidate.Modules.Count!=expected.Modules.Count)return false;
        for(int i=0;i<expected.Modules.Count;i++)
        {
            var actual=candidate.Modules[i];var canonical=expected.Modules[i];
            if(actual is null||actual.ModuleId!=canonical.ModuleId||actual.Status!=canonical.Status||
                actual.Cases is null||actual.Cases.Count!=canonical.Cases.Count||!actual.Cases.SequenceEqual(canonical.Cases))
                return false;
        }
        return true;
    }

    private static ExerciseCase Case<T>(string id,T input,string expected,Func<T,string> evaluate)
    {
        string observed;
        try{observed=evaluate(input);}
        catch(ArgumentException){observed="REJECTED_ARGUMENT";}
        catch(InvalidOperationException){observed="REJECTED_INVALID_OPERATION";}
        return new(id,JsonSerializer.Serialize(input),expected,observed);
    }
    private sealed record CapitalFixture(RafaelGrowthSnapshot Snapshot,decimal ReinvestmentPercent,
        decimal ExpectedCeiling,decimal ExpectedNetProfit);
    private static string CapitalSummary(CapitalFixture input)
    {
        var r=RafaelCapitalGrowth.Evaluate(input.Snapshot,input.ReinvestmentPercent);
        return $"{r.Status}|{r.ResearchReinvestmentCeiling==input.ExpectedCeiling&&r.TotalNetProfit==input.ExpectedNetProfit}|{r.TradingAuthorized}";
    }
    private static ExerciseCase[] CapitalCases()
    {
        var synthetic=new RafaelGrowthSnapshot(90m,30m,25m,100m,15m,false);
        var input=new CapitalFixture(synthetic,50m,7.5m,20m);
        return [
            Case("CAPITAL_RECONCILED_CEILING",input,"ANALYSIS_ONLY|True|False",CapitalSummary),
            Case("CAPITAL_RISK_LOCK_ZERO",input with{Snapshot=synthetic with{RiskLocked=true},ExpectedCeiling=0m},
                "RISK_LOCKED|True|False",CapitalSummary),
            Case("CAPITAL_LEDGER_MISMATCH_ZERO",input with{Snapshot=synthetic with{RealizedNetProfit=14m},ExpectedCeiling=0m},
                "RECONCILIATION_REQUIRED|True|False",CapitalSummary),
            Case("CAPITAL_DEPOSIT_NOT_PROFIT",input with{Snapshot=synthetic with{Cash=190m,NetContributions=200m}},
                "ANALYSIS_ONLY|True|False",CapitalSummary)
        ];
    }

    // Finite, fictitious fill rows only; no account, DB, order or market
    // acquisition. Symbol is a fixed domain token for the existing validator.
    private sealed record LedgerFixture(PaperFill[] Fills);
    private static PaperFill Fill(long id,string side,decimal price,decimal? net)=>new()
    {
        Id=id,Symbol="BTCUSDT",Side=side,Reason="SYNTHETIC_V6",
        Quantity=2m,PriceBrl=price,FeeBrl=.5m,
        ExecutedUtc=Epoch.AddMinutes(id),SignalClosedUtc=Epoch,RealizedPnlBrl=net
    };
    private static string LedgerSummary(LedgerFixture input)
    {
        var r=PaperLedgerAssessment.Evaluate(input.Fills,[]);
        if(r.Status=="RECONCILED_CLOSED_TRADES")
            return $"{r.Status}|{r.ClosedTrades==1&&r.GrossPnlBrl==4m&&r.ClosedFeesBrl==1m&&r.RealizedNetPnlBrl==3m&&r.ClosedCostBasisBrl==20.5m}";
        return $"{r.Status}|{string.Join(",",r.Reasons)}";
    }
    private static ExerciseCase[] LedgerCases()
    {
        var entry=Fill(1,"BUY",10m,null);
        var exit=Fill(2,"SELL",12m,3m);
        return [
            Case("LEDGER_NET_FEES_ONCE",new LedgerFixture([entry,exit]),"RECONCILED_CLOSED_TRADES|True",LedgerSummary),
            Case("LEDGER_NET_MISMATCH",new LedgerFixture([entry,Fill(2,"SELL",12m,4m)]),
                "INCONSISTENT_LEDGER|REALIZED_PNL_MISMATCH",LedgerSummary),
            Case("LEDGER_UNMATCHED_EXIT",new LedgerFixture([exit]),"INCONSISTENT_LEDGER|UNMATCHED_OR_INCOMPLETE_EXIT",LedgerSummary),
            Case("LEDGER_DUPLICATE_FILL",new LedgerFixture([entry,entry]),
                "INCONSISTENT_LEDGER|INVALID_OR_DUPLICATE_FILL",LedgerSummary)
        ];
    }

    private sealed record DepthFixture(SamuelDepthSnapshot Book,decimal[] Quantities,decimal FeePercent,
        decimal MaxImpactPercent,decimal MaxCostPercent,DateTimeOffset Now);
    private static DepthFixture DepthInput()=>new(
        new SamuelDepthSnapshot(1,Epoch,[new(99m,1m),new(97m,1m)],[new(100m,1m),new(102m,1m)]),
        [1m],0m,.5m,2m,Epoch);
    private static string DepthSummary(DepthFixture input)
    {
        var rows=SamuelLiquidityCapacity.Evaluate(input.Book,input.Quantities,input.FeePercent,
            input.MaxImpactPercent,input.MaxCostPercent,input.Now);
        var r=rows.Single();
        return $"{r.Status}|{r.TradingAuthorized}";
    }
    private static ExerciseCase[] DepthCases()
    {
        var input=DepthInput();
        return [
            Case("LIQUIDITY_DEPTH_RESEARCH",input,"RESEARCH_ONLY|False",DepthSummary),
            Case("LIQUIDITY_DEPTH_INSUFFICIENT",input with{Quantities=[3m]},"INSUFFICIENT_DEPTH|False",DepthSummary),
            Case("LIQUIDITY_EXCESSIVE_IMPACT",input with{Quantities=[2m]},"EXCESSIVE_IMPACT|False",DepthSummary),
            Case("LIQUIDITY_DUPLICATE_QUANTITY",input with{Quantities=[1m,1m]},"REJECTED_ARGUMENT",DepthSummary)
        ];
    }

    private sealed record StressFixture(decimal Open,decimal High,decimal Low,decimal BaseVolume,
        decimal QuoteVolume,decimal Requested,decimal MaxParticipation,decimal Multiplier);
    private static PaperLiquidityStressAudit.Quote Stress(StressFixture f)=>PaperLiquidityStressAudit.Assess(
        f.Open,f.High,f.Low,f.BaseVolume,f.QuoteVolume,f.Requested,f.MaxParticipation,f.Multiplier);
    private static bool Authority(PaperLiquidityStressAudit.Quote q)=>
        q.PaperModified||q.OrderPlacementEnabled||q.PromotionAllowed;
    private static string FeeSummary(StressFixture f)
    {
        var low=Stress(f with{Multiplier=1m});var high=Stress(f);
        var correct=low.FilledNotional==high.FilledNotional&&
            high.EstimatedRoundTripCostPct>low.EstimatedRoundTripCostPct&&high.BuyFee>low.BuyFee;
        return $"{correct}|{Authority(low)||Authority(high)}";
    }
    private static string ZeroSummary(StressFixture f)
    {
        var q=Stress(f);
        var correct=q.FilledNotional==0m&&q.UnfilledNotional==f.Requested&&q.FillFraction==0m&&
            q.EstimatedRoundTripCostPct==0m&&q.InsufficientLiquidity;
        return $"{correct}|{Authority(q)}";
    }
    private static string PartialSummary(StressFixture f)
    {
        var q=Stress(f);
        var correct=q.FilledNotional==20m&&q.UnfilledNotional==80m&&q.FillFraction==.2m&&
            q.FilledNotional+q.UnfilledNotional==q.RequestedNotional&&q.InsufficientLiquidity&&q.EstimatedRoundTripCostPct>0m;
        return $"{correct}|{Authority(q)}";
    }
    private static ExerciseCase[] CostCases()
    {
        var fixture=new StressFixture(100m,100m,100m,100m,10000m,100m,.01m,2m);
        return [
            Case("LIQUIDITY_EXCESSIVE_COST",DepthInput() with{FeePercent=1m,MaxImpactPercent=2m},"EXCESSIVE_COST|False",DepthSummary),
            Case("COST_HIGHER_FEE_WORSENS",fixture,"True|False",FeeSummary),
            Case("COST_ZERO_VOLUME_NO_FILL",fixture with{BaseVolume=0m,QuoteVolume=0m},"True|False",ZeroSummary),
            Case("COST_PARTIAL_FILL_RECONCILES",fixture with{BaseVolume=20m,QuoteVolume=2000m,High=101m,Low=99m},
                "True|False",PartialSummary)
        ];
    }

    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
}
