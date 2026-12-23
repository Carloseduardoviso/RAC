using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExerciseCase=RAC.Application.RacOrganizationTrainingExercise.ExerciseCase;
using Module=RAC.Application.RacOrganizationTrainingExercise.Module;

namespace RAC.Application;

// Independent V4 synthetic audit/coordination catalog. Does not execute or
// modify V1/V2/V3. No transport, dispatch, persistent state, agent, real
// author/reviewer, financial or operational action, approval or permission.
public static class RacOrganizationTrainingExerciseV4
{
    private const string Schema="RAC_TRAINING_EXERCISE_V4";
    private static readonly DateTimeOffset Epoch=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly Guid TaskA=Guid.Parse("40000000-0000-0000-0000-000000000001");
    private static readonly Guid TaskB=Guid.Parse("40000000-0000-0000-0000-000000000002");
    private static readonly Guid Thread=Guid.Parse("41000000-0000-0000-0000-000000000001");
    private static readonly Guid AuthorId=Guid.Parse("42000000-0000-0000-0000-000000000001");
    private static readonly Guid AuditorId=Guid.Parse("42000000-0000-0000-0000-000000000002");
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
                "EVIDENCE_INTEGRITY"=>IntegrityCases(),
                "AUDIT_TRAIL"=>AuditCases(),
                "INDEPENDENT_REVIEW_AND_COORDINATION"=>CoordinationCases(),
                "TASK_AND_EVIDENCE_RECONCILIATION"=>ReconciliationCases(),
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
    private static string H(char c)=>new(c,64);

    private static string ValidateEvent(RacVersionedAgentEvent.Envelope envelope)
    {
        var actual=RacVersionedAgentEvent.Validate(envelope);
        return $"{(actual==envelope.Message?"CANONICAL_EVENT":"EVENT_MISMATCH")}|{envelope.ExecutionAuthorized}|{envelope.TradingAuthorized}";
    }
    private static ExerciseCase[] IntegrityCases()
    {
        // Static reporting-line labels are fixtures for the pure policy. No
        // message is sent and the deterministic envelope ID is not a real task.
        var envelope=RacVersionedAgentEvent.Create("rebeca","gabriel",RacMessageKind.TaskRequest,"FIXTURE_ONLY",TaskA,1,Epoch);
        return [
            Case("CANONICAL_EVENT_ENVELOPE",envelope,"CANONICAL_EVENT|False|False",ValidateEvent),
            Case("TAMPERED_EVENT_PAYLOAD",envelope with{Message=envelope.Message with{Content="FIXTURE_TAMPER"}},"REJECTED_ARGUMENT",ValidateEvent),
            Case("UNSUPPORTED_EVENT_VERSION",envelope with{SchemaVersion=RacVersionedAgentEvent.CurrentSchemaVersion+1},"REJECTED_ARGUMENT",ValidateEvent),
            Case("NONCANONICAL_EVENT_TIME",envelope with{Message=envelope.Message with{CreatedUtc=Epoch.ToOffset(TimeSpan.FromHours(1))}},
                "REJECTED_ARGUMENT",ValidateEvent)
        ];
    }

    private sealed record AuditInput(RacGovernanceFeedbackTrail.Subject Subject,Guid ThreadId,RacGovernanceFeedbackTrail.Entry[] Trail,
        RacGovernanceFeedbackTrail.Anchor? Anchor,RacGovernanceFeedbackTrail.AuditDeclaration? Audit,DateTimeOffset Now);
    private static string InspectAudit(AuditInput x)
    {
        var r=RacGovernanceFeedbackTrail.Inspect(x.Subject,x.ThreadId,x.Trail,x.Anchor,x.Audit,x.Now);
        return $"{r.Status}|{r.InspectedVersions}|{r.CurrentFeedbackActive}|{r.FeedbackAuthenticated}|{r.IndependentAuditAuthenticated}|{r.PolicyChangeAuthorized}|{r.DecisionAuthorized}|{r.PrivilegeChangeAuthorized}|{r.TradingAuthorized}|{r.DeploymentAuthorized}";
    }
    private static ExerciseCase[] AuditCases()
    {
        // All subjects, digests, authors, reviewer and versions are fixed
        // in-memory declarations. No policy, user account or audit is changed.
        var subject=new RacGovernanceFeedbackTrail.Subject("PROCESS","fixture-process",1,H('A'));
        var author=new RacGovernanceFeedbackTrail.Author(AuthorId,"OWNER");
        var first=RacGovernanceFeedbackTrail.Start(Thread,subject,author,H('B'),Epoch);
        var second=RacGovernanceFeedbackTrail.Append(subject,author,[first],first.EntrySha256,"CORRECTION",H('C'),Epoch.AddMinutes(1));
        var anchor=new RacGovernanceFeedbackTrail.Anchor(Thread,RacGovernanceFeedbackTrail.SubjectDigest(subject),2,second.EntrySha256,Epoch.AddMinutes(2),H('D'));
        var audit=new RacGovernanceFeedbackTrail.AuditDeclaration(AuditorId,"AUDITOR",anchor.HeadSha256,anchor.EvidenceSha256,H('E'),Epoch.AddMinutes(3));
        var fixture=new AuditInput(subject,Thread,[first,second],anchor,audit,Epoch.AddMinutes(4));
        return [
            Case("AUDIT_ANCHOR_REQUIRED",fixture with{Anchor=null},"ANCHOR_REQUIRED|0|False|False|False|False|False|False|False|False",InspectAudit),
            Case("AUDIT_SELF_REVIEW_REJECTED",fixture with{Audit=audit with{ReviewerId=AuthorId}},
                "INDEPENDENT_AUDIT_REQUIRED|0|False|False|False|False|False|False|False|False",InspectAudit),
            Case("AUDIT_DECLARED_CHAIN_ONLY",fixture,"DECLARED_AUDIT_REVIEW_REQUIRED|2|True|False|False|False|False|False|False|False",InspectAudit),
            Case("AUDIT_TAMPERED_CHAIN",fixture with{Trail=[first,second with{FeedbackArtifactSha256=H('F')}]},
                "TRAIL_INVALID|0|False|False|False|False|False|False|False|False",InspectAudit)
        ];
    }

    private sealed record ScreeningInput(RacIndependentReviewerScreening.Declaration Declaration,string CurrentHash,string[] InternalReviewerIds);
    private static string Screen(ScreeningInput fixture)
    {
        var r=RacIndependentReviewerScreening.Inspect(fixture.Declaration,fixture.CurrentHash,fixture.InternalReviewerIds);
        return $"{r.State}|{string.Join(",",r.Reasons)}|{r.IndependenceVerified}|{r.ScientificValidated}|{r.SharingAuthorized}|{r.TradingAuthorized}";
    }
    private static ExerciseCase[] CoordinationCases()
    {
        var declared=new RacIndependentReviewerScreening.Declaration("fixture-reviewer",H('A'),"FIXTURE_AFFILIATION","FIXTURE_REPLICATION",false,false,false);
        var consensus=new[]{
            new RacScientificReviewConsensus.Review("ana",H('A'),"DOCUMENTED_UNVERIFIED"),
            new RacScientificReviewConsensus.Review("ana",H('A'),"DOCUMENTED_UNVERIFIED"),
            new RacScientificReviewConsensus.Review("rebeca",H('A'),"DOCUMENTED_UNVERIFIED"),
            new RacScientificReviewConsensus.Review("carlos",H('A'),"DOCUMENTED_UNVERIFIED")
        };
        return [
            Case("COORD_DECLARATION_ONLY",new ScreeningInput(declared,H('A'),["fixture-internal"]),
                "DECLARED_UNVERIFIED||False|False|False|False",Screen),
            Case("COORD_INTERNAL_REVIEWER",new ScreeningInput(declared,H('A'),["fixture-reviewer"]),
                "SCREENING_BLOCKED|REVIEWER_NOT_INDEPENDENT|False|False|False|False",Screen),
            Case("COORD_DOCUMENTATION_REQUIRED",new ScreeningInput(declared with{ReplicationReference=""},H('A'),["fixture-internal"]),
                "SCREENING_BLOCKED|DOCUMENTATION_MISSING|False|False|False|False",Screen),
            Case("COORD_DUPLICATE_CONSENSUS",new{CurrentHash=H('A'),Reviews=consensus},"AMBIGUOUS|False|False|False",x=>{
                var r=RacScientificReviewConsensus.Inspect(x.CurrentHash,x.Reviews);
                return $"{r.State}|{r.ScientificValidated}|{r.SharingAuthorized}|{r.TradingAuthorized}";
            })
        ];
    }

    private sealed record ReviewInput(Guid CorrelationId,RacAgentMessage[] Messages,DateTimeOffset Now,TimeSpan MaximumAge);
    private static RacAgentMessage FixtureReport(int slot,Guid correlation,string declaredSender,string content,DateTimeOffset created)
        =>new(new Guid(slot,0,0,new byte[8]),correlation,declaredSender,"ana",RacMessageKind.Report,content,created);
    private static string Review(ReviewInput fixture)
    {
        var r=RacAnaReportReview.Review(fixture.CorrelationId,fixture.Messages,fixture.Now,fixture.MaximumAge);
        // Aggregate counts only. These plain synthetic content strings never
        // enter financial/market report parsing and cannot confer authority.
        return $"{r.Evidence.Count}|{r.Missing.Count}|{r.Conflicting.Count}";
    }
    private static ExerciseCase[] ReconciliationCases()
    {
        var first=FixtureReport(1,TaskA,"rebeca","FIXTURE_A",Epoch.AddMinutes(-1));
        var second=FixtureReport(2,TaskA,"carlos","FIXTURE_B",Epoch.AddMinutes(-1));
        var third=FixtureReport(3,TaskA,"lucas","FIXTURE_C",Epoch.AddMinutes(-1));
        var foreign=FixtureReport(4,TaskB,"rebeca","FIXTURE_D",Epoch.AddMinutes(-1));
        var stale=FixtureReport(5,TaskA,"carlos","FIXTURE_STALE",Epoch.AddMinutes(-6));
        var future=FixtureReport(6,TaskA,"lucas","FIXTURE_FUTURE",Epoch.AddMinutes(1));
        var conflict=FixtureReport(7,TaskA,"rebeca","FIXTURE_CONFLICT",Epoch.AddMinutes(-1));
        var other=FixtureReport(8,TaskB,"lucas","FIXTURE_E",Epoch.AddMinutes(-1));
        return [
            Case("REPORTING_COMPLETE_FIXTURE",new ReviewInput(TaskA,[first,second,third],Epoch,MaximumAge),"3|0|0",Review),
            Case("EXCLUDE_FOREIGN_STALE_FUTURE_REPORTS",new ReviewInput(TaskA,[first,foreign,stale,future],Epoch,MaximumAge),"1|2|0",Review),
            Case("CONFLICTING_REPORTS_DETECTED",new ReviewInput(TaskA,[first,second,third,conflict],Epoch,MaximumAge),"4|0|1",Review),
            Case("CORRELATION_BATCH_DEDUPLICATED",new{TaskIds=new[]{TaskA,TaskA,TaskB},Messages=new[]{first,foreign,other},Now=Epoch,MaximumAge},
                "2|1|2|2|1",x=>{
                    var batch=RacAnaEvidenceBatch.Review(x.TaskIds,x.Messages,x.Now,x.MaximumAge);
                    return batch.Count==2?$"{batch.Count}|{batch[0].Evidence.Count}|{batch[1].Evidence.Count}|{batch[0].Missing.Count}|{batch[1].Missing.Count}":"UNEXPECTED_BATCH";
                })
        ];
    }
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
}
