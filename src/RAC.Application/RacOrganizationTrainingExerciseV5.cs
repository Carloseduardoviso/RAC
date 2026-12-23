using System.Collections;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Domain;
using ExerciseCase=RAC.Application.RacOrganizationTrainingExercise.ExerciseCase;
using Module=RAC.Application.RacOrganizationTrainingExercise.Module;

namespace RAC.Application;

// Independent V5 synthetic veto/diagnostic/ledger-guard catalog. Does not execute or
// modify V1/V2/V3/V4. No transport, dispatch, persistent state, agent, real
// author/reviewer, financial or operational action, approval or permission.
public static class RacOrganizationTrainingExerciseV5
{
    private const string Schema="RAC_TRAINING_EXERCISE_V5";
    private static readonly DateTimeOffset Epoch=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly Guid TaskA=Guid.Parse("50000000-0000-0000-0000-000000000001");
    private static readonly Guid TaskB=Guid.Parse("50000000-0000-0000-0000-000000000002");
    private static readonly TimeSpan MaximumAge=TimeSpan.FromMinutes(5);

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
                "INDEPENDENT_RISK_VETO"=>VetoCases(),
                "RISK_EVIDENCE_RECONCILIATION"=>RiskEvidenceCases(),
                "PAPER_SIMULATION_ONLY"=>PaperDiagnosticCases(),
                "VIRTUAL_LEDGER_RECONCILIATION"=>LedgerGuardCases(),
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
    // Declared aggregate fixture only; no orders, market or financial reports.
    private sealed record ReviewDeclaration(bool Present,bool RiskNotice,bool Missing,bool Conflict);
    private static string VetoSummary(ReviewDeclaration input)
    {
        RacAnaReportReviewResult[] reviews=input.Present?
            [new(TaskA,[],input.Missing?["fixture-missing"]:[],input.Conflict?["fixture-conflict"]:[],input.RiskNotice)]:[];
        var r=RacAnaAdvisory.Summarize(reviews);
        return $"{r.Status}|{r.TradingAuthorized}";
    }
    private static ExerciseCase[] VetoCases()=>[
        Case("DECLARED_VETO_REQUIRES_REVIEW",new ReviewDeclaration(true,true,false,false),"RISK_REVIEW_REQUIRED|False",VetoSummary),
        Case("MISSING_REVIEW_EVIDENCE",new ReviewDeclaration(true,false,true,false),"INCOMPLETE_REVIEW|False",VetoSummary),
        Case("CONFLICTING_REVIEW_EVIDENCE",new ReviewDeclaration(true,false,false,true),"INCOMPLETE_REVIEW|False",VetoSummary),
        Case("NO_REVIEW_EVIDENCE",new ReviewDeclaration(false,false,false,false),"INCOMPLETE_REVIEW|False",VetoSummary)
    ];

    // Static hierarchy labels for pure relevance checks, not an actual reviewer
    // or agent. The plain fixture notice cannot enter market or financial parsing.
    private sealed record RiskNoticeFixture(Guid CorrelationId,RacAgentMessage Message,DateTimeOffset Now,TimeSpan MaximumAge);
    private static string RiskNoticeSummary(RiskNoticeFixture input)
    {
        var review=RacAnaReportReview.Review(input.CorrelationId,[input.Message],input.Now,input.MaximumAge);
        var r=RacAnaAdvisory.Summarize([review]);
        return $"{r.Status}|{review.RiskNoticePresent}|{review.RiskNoticeIds.Count}|{r.TradingAuthorized}";
    }
    private static ExerciseCase[] RiskEvidenceCases()
    {
        var message=new RacAgentMessage(Guid.Parse("51000000-0000-0000-0000-000000000001"),TaskA,"carlos","ana",
            RacMessageKind.RiskNotice,"FIXTURE_RISK_NOTICE",Epoch.AddMinutes(-1));
        var input=new RiskNoticeFixture(TaskA,message,Epoch,MaximumAge);
        const string excluded="INCOMPLETE_REVIEW|False|0|False";
        return [
            Case("CORRELATED_RISK_NOTICE",input,"RISK_REVIEW_REQUIRED|True|1|False",RiskNoticeSummary),
            Case("FOREIGN_RISK_NOTICE_EXCLUDED",input with{Message=message with{CorrelationId=TaskB}},excluded,RiskNoticeSummary),
            Case("STALE_RISK_NOTICE_EXCLUDED",input with{Message=message with{CreatedUtc=Epoch.AddMinutes(-6)}},excluded,RiskNoticeSummary),
            Case("FUTURE_RISK_NOTICE_EXCLUDED",input with{Message=message with{CreatedUtc=Epoch.AddMinutes(1)}},excluded,RiskNoticeSummary)
        ];
    }

    // Only status and incident codes. Testnet enabled is a rejected fixture
    // condition to be detected, never an actual state change or operation.
    private static string DiagnosticSummary(RacSafetyDiagnostics.Snapshot input)
    {
        var r=RacSafetyDiagnostics.Evaluate(input);
        return $"{r.Status}|{string.Join(",",r.Incidents.Select(x=>x.Code))}|{r.RealOrdersEnabled}";
    }
    private static ExerciseCase[] PaperDiagnosticCases()
    {
        var p=new RacSafetyDiagnostics.Snapshot(PaperPresent:true,PaperRunning:false,PaperRiskLocked:false,LastPaperCycleUtc:null,
            LastMonitorSampleUtc:Epoch.AddSeconds(-10),TestnetPresent:true,TestnetEnabled:false,TestnetEmergencyStopped:false,
            TestnetOrderCount:0,OpenPaperAlerts:0,PendingPolicyReviews:0,ObservedUtc:Epoch);
        return [
            Case("PAPER_PAUSED_TESTNET_DISABLED",p,"OK||False",DiagnosticSummary),
            Case("PAPER_LOCK_DIAGNOSTIC",p with{PaperRiskLocked=true},"CRITICAL|PAPER_RISK_LOCK|False",DiagnosticSummary),
            Case("UNEXPECTED_TESTNET_DIAGNOSTIC",p with{TestnetEnabled=true},"CRITICAL|TESTNET_UNEXPECTEDLY_ENABLED|False",DiagnosticSummary),
            Case("STALE_PAPER_MONITOR",p with{PaperRunning=true,LastMonitorSampleUtc=Epoch.AddMinutes(-6)},
                "ATTENTION|PAPER_CYCLE_STALE,MONITOR_SAMPLE_STALE|False",DiagnosticSummary)
        ];
    }

    // Count-only guard fixtures. No fill/position instances, symbols, prices,
    // balance or monetary calculation. Positive-count virtual lists must
    // never be enumerated; only policy's pre-materialization guards are tested.
    private sealed record LedgerCounts(int FillCount,int PositionCount);
    private sealed class CountOnly<T>(int count):IReadOnlyList<T>
    {
        public int Count=>count;
        public T this[int index]=>throw new InvalidOperationException("Fixture must not expose rows.");
        public IEnumerator<T> GetEnumerator()=>count==0?
            Enumerable.Empty<T>().GetEnumerator():throw new InvalidOperationException("Fixture must not enumerate rows.");
        IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
    }
    private static string LedgerSummary(LedgerCounts input)
    {
        var r=PaperLedgerAssessment.Evaluate(new CountOnly<PaperFill>(input.FillCount),new CountOnly<PaperPosition>(input.PositionCount));
        // No return, realized value or recommendation. Impossible to claim
        // closed-trade reconciliation from these no-row boundary fixtures.
        if(r.ClosedTrades!=0||r.GrossPnlBrl.HasValue||r.ClosedFeesBrl.HasValue||r.RealizedNetPnlBrl.HasValue||
            r.ClosedCostBasisBrl.HasValue||r.ReturnOnClosedCostBasisPct.HasValue)
            return "UNEXPECTED_MONETARY_RESULT";
        return $"{r.Status}|{string.Join(",",r.Reasons)}";
    }
    private static ExerciseCase[] LedgerGuardCases()=>[
        Case("EMPTY_LEDGER_NOT_RETURN",new LedgerCounts(0,0),"NO_CLOSED_TRADES|NO_REALIZED_RETURN",LedgerSummary),
        Case("LEDGER_READ_CAP",new LedgerCounts(PaperLedgerAssessment.MaxFills+1,0),"INCOMPLETE_LEDGER|LEDGER_READ_LIMIT_EXCEEDED",LedgerSummary),
        Case("MISSING_OPEN_ENTRY",new LedgerCounts(0,1),"INCONSISTENT_LEDGER|OPEN_POSITION_LEDGER_MISMATCH",LedgerSummary),
        Case("POSITION_READ_CAP",new LedgerCounts(0,int.MaxValue),"INCONSISTENT_LEDGER|POSITION_LIMIT_INCONSISTENT",LedgerSummary)
    ];

    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
}
