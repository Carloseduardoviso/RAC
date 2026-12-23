using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationTrainingExerciseV4Tests
{
    [Theory]
    [InlineData("miguel","AUDIT","EVIDENCE_INTEGRITY","AUDIT_TRAIL")]
    [InlineData("ana","COORDINATION","INDEPENDENT_REVIEW_AND_COORDINATION","TASK_AND_EVIDENCE_RECONCILIATION")]
    public void Executes_only_audit_and_coordination_catalog_for_selected_plan(string member,string role,string first,string second)
    {
        var plan=RacOrganizationTrainingPolicy.Create(member,role);var report=RacOrganizationTrainingExerciseV4.Run(plan);
        Assert.Equal("RAC_TRAINING_EXERCISE_V4",report.Version);Assert.Equal("EXERCISE_SIMULATION_ONLY",report.Mode);
        Assert.Equal(plan.PlanId,report.PlanId);Assert.Equal(plan.Status,report.PlanStatus);
        Assert.Equal(plan.RequiredModules,report.Modules.Select(m=>m.ModuleId));
        Assert.Equal(new[]{first,second},report.Modules.Where(m=>m.Status=="SIMULATED_POLICY_CASES").Select(m=>m.ModuleId));
        Assert.All(report.Modules.Where(m=>m.Status=="NOT_VERIFIED"),m=>Assert.Empty(m.Cases));
        Assert.All(report.Modules.Where(m=>m.Cases.Count>0),m=>{
            Assert.Equal(4,m.Cases.Count);
            Assert.All(m.Cases,c=>{Assert.True(c.MatchesExpected);using var input=JsonDocument.Parse(c.InputJson);Assert.Equal(JsonValueKind.Object,input.RootElement.ValueKind);});
        });
        Assert.False(report.AgentExecutionVerified);Assert.False(report.TrainingApproved);
        Assert.False(report.CertificationAuthorized);Assert.False(report.ActivationAuthorized);Assert.False(report.TradingAuthorized);
        Assert.Equal(report.EvidenceSha256,RacOrganizationTrainingExerciseV4.Run(plan).EvidenceSha256);
        Assert.True(RacOrganizationTrainingExerciseV4.Verify(plan,report));
    }

    [Fact]
    public void Canonical_event_integrity_rejects_tamper_version_and_noncanonical_time()
    {
        var cases=RacOrganizationTrainingExerciseV4.Run(RacOrganizationTrainingPolicy.Create("miguel","AUDIT"))
            .Modules.SelectMany(m=>m.Cases).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        Assert.Equal("CANONICAL_EVENT|False|False",cases["CANONICAL_EVENT_ENVELOPE"].Observed);
        Assert.Equal("REJECTED_ARGUMENT",cases["TAMPERED_EVENT_PAYLOAD"].Observed);
        Assert.Equal("REJECTED_ARGUMENT",cases["UNSUPPORTED_EVENT_VERSION"].Observed);
        Assert.Equal("REJECTED_ARGUMENT",cases["NONCANONICAL_EVENT_TIME"].Observed);
        using var input=JsonDocument.Parse(cases["TAMPERED_EVENT_PAYLOAD"].InputJson);
        Assert.Equal("FIXTURE_TAMPER",input.RootElement.GetProperty("Message").GetProperty("Content").GetString());
    }

    [Fact]
    public void Audit_requires_anchor_distinct_reviewer_and_matching_chain_without_authentication()
    {
        var cases=RacOrganizationTrainingExerciseV4.Run(RacOrganizationTrainingPolicy.Create("miguel","AUDIT"))
            .Modules.SelectMany(m=>m.Cases).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        Assert.Equal("ANCHOR_REQUIRED|0|False|False|False|False|False|False|False|False",cases["AUDIT_ANCHOR_REQUIRED"].Observed);
        Assert.Equal("INDEPENDENT_AUDIT_REQUIRED|0|False|False|False|False|False|False|False|False",cases["AUDIT_SELF_REVIEW_REJECTED"].Observed);
        Assert.Equal("DECLARED_AUDIT_REVIEW_REQUIRED|2|True|False|False|False|False|False|False|False",cases["AUDIT_DECLARED_CHAIN_ONLY"].Observed);
        Assert.Equal("TRAIL_INVALID|0|False|False|False|False|False|False|False|False",cases["AUDIT_TAMPERED_CHAIN"].Observed);
        using var input=JsonDocument.Parse(cases["AUDIT_ANCHOR_REQUIRED"].InputJson);
        Assert.Equal(JsonValueKind.Null,input.RootElement.GetProperty("Anchor").ValueKind);
    }

    [Fact]
    public void Coordination_checks_documentation_and_ambiguity_without_independence_proof()
    {
        var cases=RacOrganizationTrainingExerciseV4.Run(RacOrganizationTrainingPolicy.Create("ana","COORDINATION"))
            .Modules.SelectMany(m=>m.Cases).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        Assert.Equal("DECLARED_UNVERIFIED||False|False|False|False",cases["COORD_DECLARATION_ONLY"].Observed);
        Assert.Equal("SCREENING_BLOCKED|REVIEWER_NOT_INDEPENDENT|False|False|False|False",cases["COORD_INTERNAL_REVIEWER"].Observed);
        Assert.Equal("SCREENING_BLOCKED|DOCUMENTATION_MISSING|False|False|False|False",cases["COORD_DOCUMENTATION_REQUIRED"].Observed);
        Assert.Equal("AMBIGUOUS|False|False|False",cases["COORD_DUPLICATE_CONSENSUS"].Observed);
    }

    [Fact]
    public void Reconciliation_preserves_scope_staleness_conflict_and_batch_selection()
    {
        var cases=RacOrganizationTrainingExerciseV4.Run(RacOrganizationTrainingPolicy.Create("ana","COORDINATION"))
            .Modules.SelectMany(m=>m.Cases).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        Assert.Equal("3|0|0",cases["REPORTING_COMPLETE_FIXTURE"].Observed);
        Assert.Equal("1|2|0",cases["EXCLUDE_FOREIGN_STALE_FUTURE_REPORTS"].Observed);
        Assert.Equal("4|0|1",cases["CONFLICTING_REPORTS_DETECTED"].Observed);
        Assert.Equal("2|1|2|2|1",cases["CORRELATION_BATCH_DEDUPLICATED"].Observed);
        using var input=JsonDocument.Parse(cases["EXCLUDE_FOREIGN_STALE_FUTURE_REPORTS"].InputJson);
        Assert.Equal(4,input.RootElement.GetProperty("Messages").GetArrayLength());
        Assert.True(input.RootElement.TryGetProperty("MaximumAge",out _));
    }

    [Fact]
    public void Verify_refuses_all_hash_forgery_and_catalogs_remain_separate()
    {
        var plan=RacOrganizationTrainingPolicy.Create("miguel","AUDIT");var r=RacOrganizationTrainingExerciseV4.Run(plan);
        var modules=r.Modules.ToArray();var idx=Array.FindIndex(modules,m=>m.ModuleId=="EVIDENCE_INTEGRITY");
        var cases=modules[idx].Cases.ToArray();cases[0]=cases[0] with{InputJson="{}",Expected="FORGED",Observed="FORGED"};
        modules[idx]=modules[idx] with{Cases=cases};
        var input=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema=r.Version,plan.PlanId,plan.MemberId,plan.Role,plan.Status,
            Modules=modules.Select(m=>new{m.ModuleId,Cases=m.Cases.Select(c=>new{c.Id,c.InputJson,c.Expected})})
        })));
        var result=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(modules)));
        var proof=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(r.Version+"|"+input+"|"+result)));
        Assert.False(RacOrganizationTrainingExerciseV4.Verify(plan,r with{Modules=modules,InputSha256=input,ResultSha256=result,EvidenceSha256=proof}));
        Assert.False(RacOrganizationTrainingExerciseV4.Verify(plan,r with{Version="RAC_TRAINING_EXERCISE_V3"}));
        Assert.False(RacOrganizationTrainingExerciseV4.Verify(plan,null));
        Assert.False(RacOrganizationTrainingExerciseV4.Verify(RacOrganizationTrainingPolicy.Create("ana","COORDINATION"),r));
        Assert.False(RacOrganizationTrainingExerciseV4.Verify(plan with{PlanId="bad"},r));
        Assert.Throws<ArgumentException>(()=>RacOrganizationTrainingExerciseV4.Run(plan with{RequiredModules=[]}));
        var market=RacOrganizationTrainingExerciseV4.Run(RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY"));
        Assert.All(market.Modules,m=>{Assert.Equal("NOT_VERIFIED",m.Status);Assert.Empty(m.Cases);});
        var pending=RacOrganizationTrainingExerciseV4.Run(RacOrganizationTrainingPolicy.Create("virtual-fixture","LEAD_QUANTITATIVE"));
        Assert.Empty(pending.Modules);Assert.Equal("EXECUTOR_HOMOLOGATION_REQUIRED",pending.PlanStatus);
    }
}
