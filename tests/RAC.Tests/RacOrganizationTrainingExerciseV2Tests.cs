using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationTrainingExerciseV2Tests
{
    [Theory]
    [InlineData("daniel","MARKET_DISCOVERY","PUBLIC_DATA_INTEGRITY","COVERAGE_AND_STALENESS")]
    [InlineData("lucas","EXCHANGE_HEALTH","READ_ONLY_HEALTH","TIMEOUT_AND_RECOVERY")]
    public void Runs_specialized_policies_and_replays_without_agent_training(string member,string role,string first,string second)
    {
        var plan=RacOrganizationTrainingPolicy.Create(member,role);
        var v1=RacOrganizationTrainingExercise.Run(plan);
        var report=RacOrganizationTrainingExerciseV2.Run(plan);
        Assert.Equal("RAC_TRAINING_EXERCISE_V2",report.Version);
        Assert.Equal("EXERCISE_SIMULATION_ONLY",report.Mode);Assert.Equal(plan.PlanId,report.PlanId);
        Assert.Equal(plan.RequiredModules,report.Modules.Select(x=>x.ModuleId));
        Assert.Equal(6,report.Modules.Count(x=>x.Status=="SIMULATED_POLICY_CASES"));
        foreach(var id in new[]{first,second})
        {
            Assert.Equal("NOT_VERIFIED",Assert.Single(v1.Modules,x=>x.ModuleId==id).Status);
            var module=Assert.Single(report.Modules,x=>x.ModuleId==id);Assert.Equal("SIMULATED_POLICY_CASES",module.Status);
            Assert.True(module.Cases.Count>=3);
            Assert.All(module.Cases,c=>{
                Assert.True(c.MatchesExpected);using var json=JsonDocument.Parse(c.InputJson);
                Assert.Equal(JsonValueKind.Object,json.RootElement.ValueKind);
            });
        }
        foreach(var module in v1.Modules.Where(x=>x.Cases.Count>0))
            Assert.Equal(module.Cases,Assert.Single(report.Modules,x=>x.ModuleId==module.ModuleId).Cases);
        Assert.False(report.AgentExecutionVerified);Assert.False(report.TrainingApproved);
        Assert.False(report.ActivationAuthorized);Assert.False(report.TradingAuthorized);
        Assert.NotEqual(v1.EvidenceSha256,report.EvidenceSha256);
        Assert.Matches("^[0-9A-F]{64}$",report.EvidenceSha256);
        Assert.Equal(report.EvidenceSha256,RacOrganizationTrainingExerciseV2.Run(plan).EvidenceSha256);
        Assert.True(RacOrganizationTrainingExerciseV2.Verify(plan,report));
        Assert.True(RacOrganizationTrainingExercise.Verify(plan,v1));
        Assert.Equal(v1.EvidenceSha256,RacOrganizationTrainingExercise.Run(plan).EvidenceSha256);
    }

    [Fact]
    public void Market_cases_reject_missing_provenance_crossed_market_duplicate_and_temporal_leakage()
    {
        var report=RacOrganizationTrainingExerciseV2.Run(RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY"));
        var cases=report.Modules.SelectMany(x=>x.Cases).ToDictionary(x=>x.Id,StringComparer.Ordinal);
        Assert.Equal("REJECTED|False",cases["MISSING_MARKET_PROVENANCE"].Observed);
        Assert.Equal("INSUFFICIENT_EVIDENCE|False",cases["UNKNOWN_MARKET_PROVENANCE"].Observed);
        Assert.Equal("INVALID_DATA|False|False",cases["CROSSED_MARKET"].Observed);
        Assert.Equal("STALE_OR_FUTURE_DATA|False|False",cases["STALE_MARKET"].Observed);
        Assert.Equal("STALE_OR_FUTURE_DATA|False|False",cases["FUTURE_MARKET"].Observed);
        Assert.Equal("REJECTED_ARGUMENT",cases["DUPLICATE_MARKET_OBSERVATION"].Observed);
        Assert.Equal("2|1|False",cases["PRESERVE_REJECTED_COVERAGE"].Observed);
        using var input=JsonDocument.Parse(cases["FUTURE_MARKET"].InputJson);
        Assert.True(input.RootElement.GetProperty("Observation").GetProperty("ObservedUtc").GetDateTimeOffset()>
            input.RootElement.GetProperty("Now").GetDateTimeOffset());
    }

    [Fact]
    public void Health_cases_compute_read_only_and_timeout_rate_limit_uncertainty()
    {
        var report=RacOrganizationTrainingExerciseV2.Run(RacOrganizationTrainingPolicy.Create("lucas","EXCHANGE_HEALTH"));
        var cases=report.Modules.SelectMany(x=>x.Cases).ToDictionary(x=>x.Id,StringComparer.Ordinal);
        Assert.Equal("PUBLIC_HEALTHY||False",cases["HEALTHY_PUBLIC_OBSERVATION"].Observed);
        Assert.Equal("REJECTED_ARGUMENT",cases["REJECT_REAL_ENVIRONMENT"].Observed);
        Assert.Equal("REVIEW_REQUIRED|INVALID_OBSERVATION_AGE|False",cases["FUTURE_HEALTH_OBSERVATION"].Observed);
        Assert.Equal("RATE_LIMITED|RATE_LIMITED|False",cases["RATE_LIMIT_429"].Observed);
        Assert.Equal("REVIEW_REQUIRED|UNAVAILABLE,SERVER_TIME_UNAVAILABLE|False",cases["TIMEOUT_NO_RESPONSE"].Observed);
        Assert.Equal("REVIEW_REQUIRED|HIGH_LATENCY,CLOCK_OFFSET_OR_UNCERTAINTY|False",cases["CLOCK_AND_LATENCY_UNCERTAINTY"].Observed);
        Assert.Equal("REVIEW_REQUIRED|PUBLIC_HEALTHY|False|False",cases["SUBSEQUENT_HEALTH_PROBE_FIXTURE"].Observed);
        using var input=JsonDocument.Parse(cases["TIMEOUT_NO_RESPONSE"].InputJson);
        Assert.Equal(JsonValueKind.Null,input.RootElement.GetProperty("Observation").GetProperty("HttpStatus").ValueKind);
        Assert.True(input.RootElement.TryGetProperty("MaximumAge",out _));
    }

    [Fact]
    public void Verify_reexecutes_and_rejects_forged_results_even_after_rehashing_all_fields()
    {
        var plan=RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY");
        var r=RacOrganizationTrainingExerciseV2.Run(plan);
        var modules=r.Modules.ToArray();var index=Array.FindIndex(modules,m=>m.ModuleId=="PUBLIC_DATA_INTEGRITY");
        var cases=modules[index].Cases.ToArray();
        cases[0]=cases[0] with{InputJson="{\"forged\":true}",Expected="FORGED",Observed="FORGED"};
        modules[index]=modules[index] with{Cases=cases};
        var input=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema=r.Version,plan.PlanId,plan.MemberId,plan.Role,plan.Status,
            Modules=modules.Select(x=>new{x.ModuleId,Cases=x.Cases.Select(c=>new{c.Id,c.InputJson,c.Expected})})
        })));
        var result=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(modules)));
        var proof=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(r.Version+"|"+input+"|"+result)));
        Assert.False(RacOrganizationTrainingExerciseV2.Verify(plan,r with{Modules=modules,InputSha256=input,ResultSha256=result,EvidenceSha256=proof}));
        Assert.False(RacOrganizationTrainingExerciseV2.Verify(plan,r with{Version="RAC_TRAINING_EXERCISE_V1"}));
        Assert.False(RacOrganizationTrainingExerciseV2.Verify(RacOrganizationTrainingPolicy.Create("lucas","EXCHANGE_HEALTH"),r));
        Assert.False(RacOrganizationTrainingExerciseV2.Verify(plan,null));
    }

    [Fact]
    public void Unsupported_role_and_invalid_plans_do_not_invent_training_or_specialized_cases()
    {
        var plan=RacOrganizationTrainingPolicy.Create("rebeca","RESEARCH");
        var r=RacOrganizationTrainingExerciseV2.Run(plan);
        Assert.Equal(4,r.Modules.Count(x=>x.Status=="SIMULATED_POLICY_CASES"));
        Assert.All(r.Modules.Where(m=>m.Status=="NOT_VERIFIED"),m=>Assert.Empty(m.Cases));
        Assert.Throws<ArgumentException>(()=>RacOrganizationTrainingExerciseV2.Run(plan with{RequiredModules=[]}));
        Assert.False(RacOrganizationTrainingExerciseV2.Verify(plan with{PlanId="bad"},r));
        var unsupported=RacOrganizationTrainingPolicy.Create("virtual-lab-unknown","LEAD_QUANTITATIVE");
        var blocked=RacOrganizationTrainingExerciseV2.Run(unsupported);
        Assert.Empty(blocked.Modules);Assert.Equal("EXECUTOR_HOMOLOGATION_REQUIRED",blocked.PlanStatus);
        Assert.False(blocked.AgentExecutionVerified);Assert.False(blocked.TrainingApproved);
        Assert.False(blocked.ActivationAuthorized);Assert.False(blocked.TradingAuthorized);
    }
}
