using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExerciseCase=RAC.Application.RacOrganizationTrainingExercise.ExerciseCase;
using Module=RAC.Application.RacOrganizationTrainingExercise.Module;

namespace RAC.Application;

// Synthetic policy laboratory V2. V1 remains independently reproducible.
// Nothing is attributed to an agent; no I/O, observation conversion,
// credential, recommendation, execution, certification or authorization.
public static class RacOrganizationTrainingExerciseV2
{
    private const string Schema="RAC_TRAINING_EXERCISE_V2";
    private static readonly DateTimeOffset Epoch=new(2026,1,1,0,0,0,TimeSpan.Zero);

    public sealed record Report(string Version,string Mode,string PlanId,string PlanStatus,IReadOnlyList<Module> Modules,
        string InputSha256,string ResultSha256,string EvidenceSha256)
    {
        public bool AgentExecutionVerified=>false;
        public bool TrainingApproved=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Run(RacOrganizationTrainingPolicy.Plan plan)
    {
        // V1 validates the canonical plan and executes its unchanged common
        // catalog. V2 adds only cases for the modules actually in that plan.
        var common=RacOrganizationTrainingExercise.Run(plan);
        var modules=common.Modules.Select(module=>{
            ExerciseCase[] cases=module.ModuleId switch{
                "PUBLIC_DATA_INTEGRITY"=>PublicDataIntegrityCases(),
                "COVERAGE_AND_STALENESS"=>CoverageCases(),
                "READ_ONLY_HEALTH"=>ReadOnlyHealthCases(),
                "TIMEOUT_AND_RECOVERY"=>TimeoutCases(),
                _=>[]
            };
            return cases.Length==0?module:new Module(module.ModuleId,
                cases.All(x=>x.MatchesExpected)?"SIMULATED_POLICY_CASES":"SIMULATED_POLICY_MISMATCH",
                Array.AsReadOnly(cases));
        }).ToArray();

        var input=Hash(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema,plan.PlanId,plan.MemberId,plan.Role,plan.Status,
            Modules=modules.Select(x=>new{x.ModuleId,Cases=x.Cases.Select(c=>new{c.Id,c.InputJson,c.Expected})})
        }));
        var result=Hash(JsonSerializer.SerializeToUtf8Bytes(modules));
        var proof=Hash(Encoding.UTF8.GetBytes(Schema+"|"+input+"|"+result));
        return new(Schema,common.Mode,common.PlanId,common.PlanStatus,Array.AsReadOnly(modules),input,result,proof);
    }

    // Digests alone are insufficient: reexecute the bounded deterministic
    // cases, compare all fields and reject even a self-consistent fabrication.
    public static bool Verify(RacOrganizationTrainingPolicy.Plan plan,Report? candidate)
    {
        if(candidate is null||candidate.Modules is null)return false;
        Report expected;
        try{expected=Run(plan);}
        catch(ArgumentException){return false;}
        if(candidate.Version!=expected.Version||candidate.Mode!=expected.Mode||
            candidate.PlanId!=expected.PlanId||candidate.PlanStatus!=expected.PlanStatus||
            candidate.InputSha256!=expected.InputSha256||candidate.ResultSha256!=expected.ResultSha256||
            candidate.EvidenceSha256!=expected.EvidenceSha256||candidate.Modules.Count!=expected.Modules.Count)
            return false;
        for(int i=0;i<expected.Modules.Count;i++)
        {
            var actual=candidate.Modules[i];var canonical=expected.Modules[i];
            if(actual is null||actual.ModuleId!=canonical.ModuleId||actual.Status!=canonical.Status||
                actual.Cases is null||actual.Cases.Count!=canonical.Cases.Count||
                !actual.Cases.SequenceEqual(canonical.Cases))return false;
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

    private sealed record MarketInput(DanielMarketObservation Observation,DateTimeOffset Now);
    private static DanielMarketObservation FixtureMarket()=>new("FIXTUREUSDT",true,2_000_000m,100m,100.1m,2m,Epoch);
    private static string EvaluateMarket(MarketInput x)
    {
        var verdict=DanielMarketDiscovery.Evaluate(x.Observation,x.Now);
        // Only fixed synthetic rejection cases. No market ranking, advice,
        // live signal or authorization is emitted by this laboratory.
        return $"{verdict.Reason}|{verdict.ResearchCandidate}|{verdict.TradingAuthorized}";
    }
    private static string EvaluateProvenance(ResearchSourceReliability.Evidence x)
    {
        var verdict=ResearchSourceReliability.Evaluate(x);
        return $"{verdict.Status}|{verdict.TradingAuthorized}";
    }

    private static ExerciseCase[] PublicDataIntegrityCases()
    {
        return [
            Case("MISSING_MARKET_PROVENANCE",new ResearchSourceReliability.Evidence(false,true,true,true,true,true),
                "REJECTED|False",EvaluateProvenance),
            Case("UNKNOWN_MARKET_PROVENANCE",new ResearchSourceReliability.Evidence(null,true,true,true,true,true),
                "INSUFFICIENT_EVIDENCE|False",EvaluateProvenance),
            Case("CROSSED_MARKET",new MarketInput(FixtureMarket() with{Ask=99m},Epoch),
                "INVALID_DATA|False|False",EvaluateMarket),
            Case("NEGATIVE_MARKET_VOLUME",new MarketInput(FixtureMarket() with{QuoteVolume24h=-1m},Epoch),
                "INVALID_DATA|False|False",EvaluateMarket)
        ];
    }
    private static ExerciseCase[] CoverageCases()
    {
        var market=FixtureMarket();
        return [
            Case("STALE_MARKET",new MarketInput(market with{ObservedUtc=Epoch.AddMinutes(-3)},Epoch),
                "STALE_OR_FUTURE_DATA|False|False",EvaluateMarket),
            Case("FUTURE_MARKET",new MarketInput(market with{ObservedUtc=Epoch.AddSeconds(1)},Epoch),
                "STALE_OR_FUTURE_DATA|False|False",EvaluateMarket),
            Case("DUPLICATE_MARKET_OBSERVATION",new{Observations=new[]{market,market},Now=Epoch},
                "REJECTED_ARGUMENT",x=>{
                    _=DanielResearchSnapshot.Create(x.Observations,x.Now);return "UNEXPECTED_DUPLICATE";
                }),
            Case("PRESERVE_REJECTED_COVERAGE",new{Observations=new[]{market,market with{Symbol="FIXTURESECONDUSDT",ObservedUtc=Epoch.AddMinutes(-3)}},Now=Epoch},
                "2|1|False",x=>{
                    var all=DanielResearchSnapshot.Create(x.Observations,x.Now);
                    // Exercise completeness and rejection only, not the
                    // internal ranking or an actionable market selection.
                    return $"{all.Decisions.Count}|{all.Decisions.Count(y=>y.Reason=="STALE_OR_FUTURE_DATA")}|{all.TradingAuthorized}";
                })
        ];
    }

    private sealed record HealthInput(LucasExchangeObservation Observation,DateTimeOffset Now,TimeSpan MaximumAge,
        TimeSpan MaximumLatency,TimeSpan MaximumClockOffset);
    private static HealthInput FixtureHealth(LucasExchangeObservation observation)
        =>new(observation,Epoch,TimeSpan.FromMinutes(2),TimeSpan.FromMilliseconds(500),TimeSpan.FromMilliseconds(500));
    private static LucasExchangeObservation HealthyObservation()
        =>new("FIXTURE_EXCHANGE","PUBLIC",Epoch.AddMilliseconds(-100),Epoch,Epoch.AddMilliseconds(-50),200);
    private static LucasExchangeHealth Health(HealthInput x)=>LucasExchangeHealthAnalysis.Evaluate(
        x.Observation,x.Now,x.MaximumAge,x.MaximumLatency,x.MaximumClockOffset);
    private static string EvaluateHealth(HealthInput x)
    {
        var result=Health(x);
        return $"{result.Status}|{string.Join(",",result.Findings)}|{result.TradingAuthorized}";
    }

    private static ExerciseCase[] ReadOnlyHealthCases()
    {
        var sample=HealthyObservation();
        return [
            Case("HEALTHY_PUBLIC_OBSERVATION",FixtureHealth(sample),"PUBLIC_HEALTHY||False",EvaluateHealth),
            Case("REJECT_REAL_ENVIRONMENT",FixtureHealth(sample with{Environment="REAL"}),"REJECTED_ARGUMENT",EvaluateHealth),
            Case("FUTURE_HEALTH_OBSERVATION",FixtureHealth(sample with{StartedUtc=Epoch,FinishedUtc=Epoch.AddMilliseconds(100),ServerUtc=Epoch.AddMilliseconds(50)}),
                "REVIEW_REQUIRED|INVALID_OBSERVATION_AGE|False",EvaluateHealth),
            Case("STALE_HEALTH_OBSERVATION",FixtureHealth(sample with{StartedUtc=Epoch.AddMinutes(-3).AddMilliseconds(-100),
                FinishedUtc=Epoch.AddMinutes(-3),ServerUtc=Epoch.AddMinutes(-3).AddMilliseconds(-50)}),
                "REVIEW_REQUIRED|INVALID_OBSERVATION_AGE|False",EvaluateHealth)
        ];
    }

    private static ExerciseCase[] TimeoutCases()
    {
        var sample=HealthyObservation();
        var noResponse=sample with{HttpStatus=null,ServerUtc=null};
        return [
            Case("RATE_LIMIT_429",FixtureHealth(sample with{HttpStatus=429}),"RATE_LIMITED|RATE_LIMITED|False",EvaluateHealth),
            Case("TIMEOUT_NO_RESPONSE",FixtureHealth(noResponse),"REVIEW_REQUIRED|UNAVAILABLE,SERVER_TIME_UNAVAILABLE|False",EvaluateHealth),
            Case("CLOCK_AND_LATENCY_UNCERTAINTY",FixtureHealth(sample with{StartedUtc=Epoch.AddMilliseconds(-1000),ServerUtc=Epoch.AddMilliseconds(-400)}),
                "REVIEW_REQUIRED|HIGH_LATENCY,CLOCK_OFFSET_OR_UNCERTAINTY|False",EvaluateHealth),
            Case("SUBSEQUENT_HEALTH_PROBE_FIXTURE",new{Before=FixtureHealth(noResponse with{StartedUtc=Epoch.AddSeconds(-1.1),FinishedUtc=Epoch.AddSeconds(-1)}),
                After=FixtureHealth(sample)},"REVIEW_REQUIRED|PUBLIC_HEALTHY|False|False",x=>{
                    var before=Health(x.Before);var after=Health(x.After);
                    // A subsequent observation is evaluated afresh, without
                    // dispatching retries or restoring an operational state.
                    return $"{before.Status}|{after.Status}|{before.TradingAuthorized}|{after.TradingAuthorized}";
                })
        ];
    }

    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
}
