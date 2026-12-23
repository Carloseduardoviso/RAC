using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExerciseCase=RAC.Application.RacOrganizationTrainingExercise.ExerciseCase;
using Module=RAC.Application.RacOrganizationTrainingExercise.Module;

namespace RAC.Application;

// Separate synthetic scientific/diagnostic replay catalog, not cumulative.
// V1 and V2 are unchanged. No market prices, strategy, finance, live source,
// transport, agent, persistent data, training approval or authority.
public static class RacOrganizationTrainingExerciseV3
{
    private const string Schema="RAC_TRAINING_EXERCISE_V3";
    private const string Source="fixture-diagnostic";
    private static readonly DateTimeOffset Epoch=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly TimeSpan MaximumAge=TimeSpan.FromMinutes(2);
    private static readonly Guid FirstId=Guid.Parse("30000000-0000-0000-0000-000000000001");
    private static readonly Guid SecondId=Guid.Parse("30000000-0000-0000-0000-000000000002");
    private static readonly string SourceDigest=new('A',64);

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
        ArgumentNullException.ThrowIfNull(plan);
        var canonical=RacOrganizationTrainingPolicy.Create(plan.MemberId,plan.Role);
        if(plan.RequiredModules is null||plan.PlanId!=canonical.PlanId||plan.Status!=canonical.Status||
            !plan.RequiredModules.SequenceEqual(canonical.RequiredModules,StringComparer.Ordinal))
            throw new ArgumentException("Invalid canonical exercise plan.",nameof(plan));

        var modules=canonical.RequiredModules.Select(id=>{
            ExerciseCase[] cases=id switch{
                "SCIENTIFIC_REVIEW"=>ScientificCases(),
                "HISTORICAL_REPLAY"=>HistoricalCases(),
                "TEMPORAL_VALIDATION_AND_REJECTION"=>TemporalCases(),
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

    private static string InspectChecklist(RacScientificReviewChecklist.Assessment fixture)
    {
        var r=RacScientificReviewChecklist.Inspect(fixture);
        return $"{r.Status}|{string.Join(",",r.MissingCriteria)}|{r.ScientificValidated}|{r.SharingAuthorized}|{r.TradingAuthorized}";
    }
    private sealed record ScreeningInput(RacIndependentReviewerScreening.Declaration Declaration,string CurrentHash,string[] InternalReviewerIds);
    private static string Screen(ScreeningInput fixture)
    {
        var r=RacIndependentReviewerScreening.Inspect(fixture.Declaration,fixture.CurrentHash,fixture.InternalReviewerIds);
        return $"{r.State}|{string.Join(",",r.Reasons)}|{r.IndependenceVerified}|{r.ScientificValidated}|{r.SharingAuthorized}|{r.TradingAuthorized}";
    }
    private static ExerciseCase[] ScientificCases()
    {
        // Fixed documentary placeholders solely for completeness checks:
        // no actual study, replicated result, human reviewer or source.
        var complete=new RacScientificReviewChecklist.Assessment("FIXTURE_HYPOTHESIS","FIXTURE_METHOD","FIXTURE_DATASET",
            "FIXTURE_RESULT","FIXTURE_LIMITATIONS","FIXTURE_REPLICATION_REFERENCE","FIXTURE_APPLICABILITY");
        var declared=new RacIndependentReviewerScreening.Declaration("fixture-reviewer",SourceDigest,
            "FIXTURE_AFFILIATION","FIXTURE_REPLICATION_REFERENCE",false,false,false);
        return [
            Case("MISSING_REPLICATION_DOCUMENT",complete with{IndependentReplicationReference=null},
                "INCOMPLETE|INDEPENDENT_REPLICATION_REFERENCE|False|False|False",InspectChecklist),
            Case("COMPLETE_DOCUMENTARY_CHECKLIST",complete,"DOCUMENTED_UNVERIFIED||False|False|False",InspectChecklist),
            Case("INTERNAL_REVIEWER_REJECTED",new ScreeningInput(declared,SourceDigest,["fixture-reviewer"]),
                "SCREENING_BLOCKED|REVIEWER_NOT_INDEPENDENT|False|False|False|False",Screen),
            Case("SOURCE_AND_CONFLICT_REJECTED",new ScreeningInput(declared with{SourceSha256=new string('B',64),FinancialConflict=null},
                SourceDigest,["fixture-internal"]),
                "SCREENING_BLOCKED|SOURCE_NOT_BOUND,CONFLICT_OR_UNDECLARED|False|False|False|False",Screen)
        ];
    }

    private sealed record ReplayInput(string SourceId,DateTimeOffset DecisionUtc,TimeSpan MaximumAge,
        RacDiagnosticReplayEnvelope[] Observations);
    private sealed record CompareInput(string SourceId,DateTimeOffset DecisionUtc,TimeSpan MaximumAge,
        RacDiagnosticReplayEnvelope[] Baseline,RacDiagnosticReplayEnvelope[] Alternative);

    private static RacDiagnosticReplayEnvelope Fixture(Guid id,DateTimeOffset observed,DateTimeOffset available,bool locked=false)
    {
        // Read-only monitoring metadata, no orders present, no balances or
        // prices. "locked" is a declared fixture state, not a state mutation.
        var snapshot=new RacSafetyDiagnostics.Snapshot(PaperPresent:true,PaperRunning:false,PaperRiskLocked:locked,
            LastPaperCycleUtc:null,LastMonitorSampleUtc:observed,TestnetPresent:true,TestnetEnabled:false,TestnetEmergencyStopped:false,
            TestnetOrderCount:0,OpenPaperAlerts:0,PendingPolicyReviews:0,ObservedUtc:observed);
        return RacOperationalDecisionReplay.Seal(new(id,Source,available,snapshot));
    }
    private static ReplayInput ReplayFixtures(params RacDiagnosticReplayEnvelope[] records)=>new(Source,Epoch,MaximumAge,records);
    private static RacDiagnosticReplayEnvelope Known()=>Fixture(FirstId,Epoch.AddSeconds(-30),Epoch.AddSeconds(-29));
    private static string ReplaySummary(ReplayInput input)
    {
        var r=RacOperationalDecisionReplay.Replay(input.SourceId,input.DecisionUtc,input.MaximumAge,input.Observations);
        return $"{r.Status}|{r.DiagnosticStatus??""}|{string.Join(",",r.IncidentCodes)}|{r.HistoricalDecisionAuthenticated}|{r.OriginVerified}|{r.RiskChangeAuthorized}|{r.RuntimeActionAuthorized}|{r.TradingAuthorized}";
    }
    private static string CompareReplay(CompareInput input)
    {
        var baseline=RacOperationalDecisionReplay.Replay(input.SourceId,input.DecisionUtc,input.MaximumAge,input.Baseline);
        var alternative=RacOperationalDecisionReplay.Replay(input.SourceId,input.DecisionUtc,input.MaximumAge,input.Alternative);
        return $"{alternative.Status}|{baseline.ReplaySha256==alternative.ReplaySha256}|{alternative.HistoricalDecisionAuthenticated}|{alternative.TradingAuthorized}";
    }

    private static ExerciseCase[] HistoricalCases()
    {
        var known=Known();
        var other=Fixture(SecondId,Epoch.AddSeconds(-60),Epoch.AddSeconds(-59));
        var tampered=known with{Observation=known.Observation with{Snapshot=known.Observation.Snapshot with{PaperRiskLocked=true}}};
        var conflicting=Fixture(FirstId,known.Observation.Snapshot.ObservedUtc,known.Observation.AvailableUtc,true);
        return [
            Case("SYNTHETIC_DIAGNOSTIC_REPLAY",ReplayFixtures(known),"REPLAYED_SYNTHETIC_DIAGNOSTIC|OK||False|False|False|False|False",ReplaySummary),
            Case("TAMPERED_DIAGNOSTIC_ENVELOPE",ReplayFixtures(tampered),"INVALID_HISTORICAL_EVIDENCE|||False|False|False|False|False",ReplaySummary),
            Case("CONFLICTING_DIAGNOSTIC_IDENTITY",ReplayFixtures(known,conflicting),"CONFLICTING_HISTORICAL_IDENTITY|||False|False|False|False|False",ReplaySummary),
            Case("REORDER_REPLAY_FIXTURE",new CompareInput(Source,Epoch,MaximumAge,[known,other],[other,known]),
                "REPLAYED_SYNTHETIC_DIAGNOSTIC|True|False|False",CompareReplay)
        ];
    }
    private static ExerciseCase[] TemporalCases()
    {
        var known=Known();var future=Fixture(SecondId,Epoch.AddSeconds(-5),Epoch.AddSeconds(1),true);
        var stale=Fixture(FirstId,Epoch.AddMinutes(-3),Epoch.AddMinutes(-3).AddSeconds(1));
        var ambiguous=Fixture(SecondId,known.Observation.Snapshot.ObservedUtc,known.Observation.AvailableUtc);
        return [
            Case("FUTURE_AVAILABILITY_IGNORED",new CompareInput(Source,Epoch,MaximumAge,[known],[known,future]),
                "REPLAYED_SYNTHETIC_DIAGNOSTIC|True|False|False",CompareReplay),
            Case("ONLY_FUTURE_AVAILABILITY",ReplayFixtures(future),"NO_HISTORICAL_OBSERVATION|||False|False|False|False|False",ReplaySummary),
            Case("STALE_DIAGNOSTIC",ReplayFixtures(stale),"STALE_HISTORICAL_OBSERVATION|||False|False|False|False|False",ReplaySummary),
            Case("AMBIGUOUS_DIAGNOSTIC_TIMESTAMP",ReplayFixtures(known,ambiguous),"AMBIGUOUS_HISTORICAL_OBSERVATION|||False|False|False|False|False",ReplaySummary)
        ];
    }
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
}
