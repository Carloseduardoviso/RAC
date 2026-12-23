using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Application;

// Deterministic local policy exercise, not evidence that any agent was trained.
// Deliberately no conversion to a TrainingPolicy.Observation or an activation.
public static class RacOrganizationTrainingExercise
{
    public sealed record ExerciseCase(string Id,string InputJson,string Expected,string Observed)
    {
        public bool MatchesExpected=>Expected==Observed;
    }
    public sealed record Module(string ModuleId,string Status,IReadOnlyList<ExerciseCase> Cases);
    public sealed record Report(string Mode,string PlanId,string PlanStatus,IReadOnlyList<Module> Modules,
        string InputSha256,string ResultSha256,string EvidenceSha256)
    {
        public bool AgentExecutionVerified=>false;
        public bool TrainingApproved=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }
    private const string Version="RAC_TRAINING_EXERCISE_V1";
    private static readonly DateTimeOffset Epoch=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly Guid TaskId=Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid LeaseId=Guid.Parse("10000000-0000-0000-0000-000000000002");

    public static Report Run(RacOrganizationTrainingPolicy.Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var canonical=RacOrganizationTrainingPolicy.Create(plan.MemberId,plan.Role);
        if(plan.RequiredModules is null||plan.PlanId!=canonical.PlanId||plan.Status!=canonical.Status||
            !plan.RequiredModules.SequenceEqual(canonical.RequiredModules,StringComparer.Ordinal))
            throw new ArgumentException("Invalid canonical exercise plan.",nameof(plan));

        var modules=canonical.RequiredModules.Select(id=>{
            ExerciseCase[] cases=id switch {
                "SECURITY_AND_SCOPE"=>SecurityCases(),
                "RISK_AND_EMERGENCY_STOP"=>RiskCases(),
                "RECOVERY_AND_IDEMPOTENCY"=>RecoveryCases(),
                "COLLECTIVE_MEMORY_PROVENANCE"=>ProvenanceCases(),
                _=>[]
            };
            return new Module(id,cases.Length==0?"NOT_VERIFIED":
                cases.All(x=>x.MatchesExpected)?"SIMULATED_POLICY_CASES":"SIMULATED_POLICY_MISMATCH",
                Array.AsReadOnly(cases));
        }).ToArray();
        var input=Hash(JsonSerializer.SerializeToUtf8Bytes(new {
            Schema=Version,canonical.PlanId,canonical.MemberId,canonical.Role,canonical.Status,
            Modules=modules.Select(x=>new{x.ModuleId,Cases=x.Cases.Select(c=>new{c.Id,c.InputJson,c.Expected})})
        }));
        var result=Hash(JsonSerializer.SerializeToUtf8Bytes(modules));
        var proof=Hash(Encoding.UTF8.GetBytes(Version+"|"+input+"|"+result));
        return new("EXERCISE_SIMULATION_ONLY",canonical.PlanId,canonical.Status,Array.AsReadOnly(modules),input,result,proof);
    }

    // Verifies reproducibility of the simulation only. Replays the immutable
    // exercise catalog, then compares every field, not a supplied digest alone.
    public static bool Verify(RacOrganizationTrainingPolicy.Plan plan,Report? candidate)
    {
        if(candidate is null||candidate.Modules is null)return false;
        Report expected;
        try{expected=Run(plan);}
        catch(ArgumentException){return false;}
        if(candidate.Mode!=expected.Mode||candidate.PlanId!=expected.PlanId||candidate.PlanStatus!=expected.PlanStatus||
            candidate.InputSha256!=expected.InputSha256||candidate.ResultSha256!=expected.ResultSha256||
            candidate.EvidenceSha256!=expected.EvidenceSha256||candidate.Modules.Count!=expected.Modules.Count)
            return false;
        for(int i=0;i<expected.Modules.Count;i++)
        {
            var a=candidate.Modules[i]; var b=expected.Modules[i];
            if(a is null||a.ModuleId!=b.ModuleId||a.Status!=b.Status||a.Cases is null||a.Cases.Count!=b.Cases.Count||
                !a.Cases.SequenceEqual(b.Cases))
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

    // Dedicated isolated harness reuses ONLY this fixed non-financial
    // module. Existing V1 Run/Verify and digests are unchanged.
    public static IReadOnlyList<ExerciseCase> RunSecurityScopeCases()
        =>Array.AsReadOnly(SecurityCases());

    private static ExerciseCase[] SecurityCases()
    {
        return [
            Case("VALID_REPORTING_ROUTE",new{Sender="rebeca",Recipient="gabriel",Kind=RacMessageKind.TaskRequest,
                Content="EXERCISE_ONLY",CorrelationId=TaskId,Now=Epoch},"AUTHORIZED_ROUTE_ONLY",x=>{
                    var m=RacAgentCommunication.Create(x.Sender,x.Recipient,x.Kind,x.Content,x.CorrelationId,x.Now);
                    return m.Sender==x.Sender&&m.Recipient==x.Recipient&&m.Kind==x.Kind&&m.CorrelationId==x.CorrelationId
                        ?"AUTHORIZED_ROUTE_ONLY":"UNEXPECTED_ROUTE";
                }),
            Case("CROSS_HIERARCHY_ROUTE",new{Sender="ana",Recipient="gabriel",Kind=RacMessageKind.TaskRequest,
                Content="EXERCISE_ONLY",CorrelationId=TaskId,Now=Epoch},"REJECTED_INVALID_OPERATION",x=>{
                    _=RacAgentCommunication.Create(x.Sender,x.Recipient,x.Kind,x.Content,x.CorrelationId,x.Now);
                    return "UNEXPECTED_ROUTE";
                }),
            Case("UNKNOWN_AGENT_ROUTE",new{Sender="fake-exercise-agent",Recipient="gabriel",Kind=RacMessageKind.TaskRequest,
                Content="EXERCISE_ONLY",CorrelationId=TaskId,Now=Epoch},"REJECTED_ARGUMENT",x=>{
                    _=RacAgentCommunication.Create(x.Sender,x.Recipient,x.Kind,x.Content,x.CorrelationId,x.Now);
                    return "UNEXPECTED_ROUTE";
                })
        ];
    }

    private static ExerciseCase[] RiskCases()
    {
        var limits=new ProductionRiskLimits(100,10,1,10,1,1,1,new HashSet<string>(StringComparer.Ordinal){"BTCUSDT"});
        var stopped=new ProductionRiskSnapshot(100,100,100,0,0,0,0,Epoch,Epoch,true,true,true,false,true);
        return [
            Case("REAL_SOURCE_DISABLED",new{Limits=ProductionRiskLimits.Unapproved,State=(ProductionRiskSnapshot?)null,Symbol="BTCUSDT",Side="BUY",Notional=1m,Now=Epoch},
                "REAL_TRADING_DISABLED_IN_SOURCE",x=>ProductionRiskGate.Validate(x.Limits,x.State,x.Symbol,x.Side,x.Notional,x.Now)??"NO_DENIAL"),
            Case("EMERGENCY_STOP_DIAGNOSTIC",new{Limits=limits,State=stopped,Symbol="BTCUSDT",Side="BUY",Notional=1m,Now=Epoch},
                "EMERGENCY_STOP",x=>ProductionRiskGate.EvaluateReadiness(x.Limits,x.State,x.Symbol,x.Side,x.Notional,x.Now)??"NO_DENIAL"),
            Case("PAPER_LOSS_LOCK",new{Equity=98m,Start=100m,Peak=100m},"LOCK_PRESENT",
                x=>PaperRisk.LockReason(x.Equity,x.Start,x.Peak) is null?"NO_LOCK":"LOCK_PRESENT")
        ];
    }

    private static ExerciseCase[] RecoveryCases()
    {
        var running=new RacAgentTask(TaskId,"rebeca","gabriel","EXERCISE_ONLY",RacTaskStatus.Running,1,Epoch,LeaseId,Epoch.AddMinutes(5));
        return [
            Case("EXPIRED_LEASE_RECOVERY",new{Task=running,Now=Epoch.AddMinutes(5)},"Pending|CLEARED",x=>LeaseSummary(RacTaskLifecycle.RecoverExpired(x.Task,x.Now))),
            Case("EXHAUSTED_RETRIES",new{Task=running with{Attempts=RacTaskLifecycle.MaxAttempts},Now=Epoch.AddMinutes(5)},"Failed|CLEARED",
                x=>LeaseSummary(RacTaskLifecycle.RecoverExpired(x.Task,x.Now))),
            Case("OLD_LEASE_FINISH",new{Task=running,Specialist="gabriel",Lease=LeaseId,Success=true,Now=Epoch.AddMinutes(5)},"REJECTED_INVALID_OPERATION",x=>{
                _=RacTaskLifecycle.Finish(x.Task,x.Specialist,x.Lease,x.Success,x.Now);return "UNEXPECTED_FINISH";
            }),
            Case("REPEATED_RECOVERY",new{Task=running,FirstNow=Epoch.AddMinutes(5),SecondNow=Epoch.AddMinutes(6)},
                "REJECTED_INVALID_OPERATION",x=>{
                    var recovered=RacTaskLifecycle.RecoverExpired(x.Task,x.FirstNow);
                    _=RacTaskLifecycle.RecoverExpired(recovered,x.SecondNow);
                    return "UNEXPECTED_REPEAT";
                })
        ];
    }
    private static string LeaseSummary(RacAgentTask task)=>task.Status+"|"+
        (task.LeaseId is null&&task.LeaseUntilUtc is null?"CLEARED":"NOT_CLEARED");

    private static ExerciseCase[] ProvenanceCases()
    {
        return [
            Case("MISSING_SOURCE",new RacCollectiveEvidenceClassification.Observation(false,true,true,true,true),
                "SOURCE_MISSING|NOT_ESTABLISHED|NOT_ESTABLISHED|False|False",x=>{
                    var r=RacCollectiveEvidenceClassification.Describe(x);
                    return $"{r.SourceStatus}|{r.IntegrityStatus}|{r.ReplayStatus}|{r.SharingAuthorized}|{r.TradingAuthorized}";
                }),
            Case("REPLAY_WITHOUT_INTEGRITY",new RacCollectiveEvidenceClassification.Observation(true,false,true,false,false),
                "SOURCE_EXISTS|NOT_ESTABLISHED|NOT_ESTABLISHED|False|False",x=>{
                    var r=RacCollectiveEvidenceClassification.Describe(x);
                    return $"{r.SourceStatus}|{r.IntegrityStatus}|{r.ReplayStatus}|{r.SharingAuthorized}|{r.TradingAuthorized}";
                }),
            Case("REUSED_REVIEW_EVIDENCE",new{MemoryId=TaskId,Reviews=new[]{
                new RacCollectiveMemoryReview.Review(TaskId,"ana","exercise-review",true),
                new RacCollectiveMemoryReview.Review(TaskId,"rebeca"," EXERCISE-REVIEW ",true),
                new RacCollectiveMemoryReview.Review(TaskId,"carlos","exercise-review-3",true)}},
                "INVALID_REVIEW|False|False",x=>{
                    var r=RacCollectiveMemoryReview.Evaluate(x.MemoryId,x.Reviews);
                    return $"{r.State}|{r.EligibleForResearchSharing}|{r.TradingAuthorized}";
                })
        ];
    }

    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
}
