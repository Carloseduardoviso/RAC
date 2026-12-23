using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationTrainingExerciseV3Tests
{
    [Theory]
    [InlineData("rebeca","RESEARCH","SCIENTIFIC_REVIEW","HISTORICAL_REPLAY")]
    [InlineData("gabriel","QUANTITATIVE_RESEARCH","HISTORICAL_REPLAY","TEMPORAL_VALIDATION_AND_REJECTION")]
    public void Executes_only_science_and_diagnostic_replay_without_attribution(string member,string role,string first,string second)
    {
        var plan=RacOrganizationTrainingPolicy.Create(member,role);
        var v1=RacOrganizationTrainingExercise.Run(plan);
        var v2=RacOrganizationTrainingExerciseV2.Run(plan);
        var report=RacOrganizationTrainingExerciseV3.Run(plan);
        Assert.Equal("RAC_TRAINING_EXERCISE_V3",report.Version);
        Assert.Equal("EXERCISE_SIMULATION_ONLY",report.Mode);Assert.Equal(plan.PlanId,report.PlanId);
        Assert.Equal(plan.RequiredModules,report.Modules.Select(x=>x.ModuleId));
        Assert.Equal(new[]{first,second},report.Modules.Where(x=>x.Status=="SIMULATED_POLICY_CASES").Select(x=>x.ModuleId));
        Assert.All(report.Modules.Where(x=>x.Status=="NOT_VERIFIED"),x=>Assert.Empty(x.Cases));
        foreach(var module in report.Modules.Where(x=>x.Cases.Count>0))
        {
            Assert.Equal(4,module.Cases.Count);
            Assert.All(module.Cases,c=>{Assert.True(c.MatchesExpected);using var input=JsonDocument.Parse(c.InputJson);Assert.Equal(JsonValueKind.Object,input.RootElement.ValueKind);});
        }
        Assert.False(report.AgentExecutionVerified);Assert.False(report.TrainingApproved);
        Assert.False(report.ActivationAuthorized);Assert.False(report.TradingAuthorized);
        Assert.NotEqual(v1.EvidenceSha256,report.EvidenceSha256);Assert.NotEqual(v2.EvidenceSha256,report.EvidenceSha256);
        Assert.Equal(report.EvidenceSha256,RacOrganizationTrainingExerciseV3.Run(plan).EvidenceSha256);
        Assert.True(RacOrganizationTrainingExerciseV3.Verify(plan,report));
        Assert.True(RacOrganizationTrainingExercise.Verify(plan,v1));Assert.True(RacOrganizationTrainingExerciseV2.Verify(plan,v2));
        Assert.Equal(v1.EvidenceSha256,RacOrganizationTrainingExercise.Run(plan).EvidenceSha256);
        Assert.Equal(v2.EvidenceSha256,RacOrganizationTrainingExerciseV2.Run(plan).EvidenceSha256);
    }

    [Fact]
    public void Documentary_review_and_screening_are_not_independent_proof()
    {
        var plan=RacOrganizationTrainingPolicy.Create("rebeca","RESEARCH");
        var cases=RacOrganizationTrainingExerciseV3.Run(plan).Modules.SelectMany(m=>m.Cases).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        Assert.Equal("INCOMPLETE|INDEPENDENT_REPLICATION_REFERENCE|False|False|False",cases["MISSING_REPLICATION_DOCUMENT"].Observed);
        Assert.Equal("DOCUMENTED_UNVERIFIED||False|False|False",cases["COMPLETE_DOCUMENTARY_CHECKLIST"].Observed);
        Assert.Equal("SCREENING_BLOCKED|REVIEWER_NOT_INDEPENDENT|False|False|False|False",cases["INTERNAL_REVIEWER_REJECTED"].Observed);
        Assert.Equal("SCREENING_BLOCKED|SOURCE_NOT_BOUND,CONFLICT_OR_UNDECLARED|False|False|False|False",cases["SOURCE_AND_CONFLICT_REJECTED"].Observed);
        using var input=JsonDocument.Parse(cases["MISSING_REPLICATION_DOCUMENT"].InputJson);
        Assert.Equal(JsonValueKind.Null,input.RootElement.GetProperty("IndependentReplicationReference").ValueKind);
    }

    [Fact]
    public void Historical_diagnostic_replay_validates_tamper_identity_and_order_only()
    {
        var cases=RacOrganizationTrainingExerciseV3.Run(RacOrganizationTrainingPolicy.Create("gabriel","QUANTITATIVE_RESEARCH"))
            .Modules.SelectMany(m=>m.Cases).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        Assert.Equal("REPLAYED_SYNTHETIC_DIAGNOSTIC|OK||False|False|False|False|False",cases["SYNTHETIC_DIAGNOSTIC_REPLAY"].Observed);
        Assert.Equal("INVALID_HISTORICAL_EVIDENCE|||False|False|False|False|False",cases["TAMPERED_DIAGNOSTIC_ENVELOPE"].Observed);
        Assert.Equal("CONFLICTING_HISTORICAL_IDENTITY|||False|False|False|False|False",cases["CONFLICTING_DIAGNOSTIC_IDENTITY"].Observed);
        Assert.Equal("REPLAYED_SYNTHETIC_DIAGNOSTIC|True|False|False",cases["REORDER_REPLAY_FIXTURE"].Observed);
        using var input=JsonDocument.Parse(cases["TAMPERED_DIAGNOSTIC_ENVELOPE"].InputJson);
        Assert.True(input.RootElement.TryGetProperty("Observations",out _));
        Assert.True(input.RootElement.TryGetProperty("MaximumAge",out _));
    }

    [Fact]
    public void Temporal_cases_exclude_future_and_reject_stale_and_ambiguous_observations()
    {
        var cases=RacOrganizationTrainingExerciseV3.Run(RacOrganizationTrainingPolicy.Create("gabriel","QUANTITATIVE_RESEARCH"))
            .Modules.SelectMany(m=>m.Cases).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        Assert.Equal("REPLAYED_SYNTHETIC_DIAGNOSTIC|True|False|False",cases["FUTURE_AVAILABILITY_IGNORED"].Observed);
        Assert.Equal("NO_HISTORICAL_OBSERVATION|||False|False|False|False|False",cases["ONLY_FUTURE_AVAILABILITY"].Observed);
        Assert.Equal("STALE_HISTORICAL_OBSERVATION|||False|False|False|False|False",cases["STALE_DIAGNOSTIC"].Observed);
        Assert.Equal("AMBIGUOUS_HISTORICAL_OBSERVATION|||False|False|False|False|False",cases["AMBIGUOUS_DIAGNOSTIC_TIMESTAMP"].Observed);
        using var input=JsonDocument.Parse(cases["ONLY_FUTURE_AVAILABILITY"].InputJson);
        Assert.True(input.RootElement.GetProperty("Observations")[0].GetProperty("Observation").GetProperty("AvailableUtc").GetDateTimeOffset()>
            input.RootElement.GetProperty("DecisionUtc").GetDateTimeOffset());
    }

    [Fact]
    public void All_hash_recomputed_forgery_does_not_verify_and_other_catalogs_stay_unexecuted()
    {
        var plan=RacOrganizationTrainingPolicy.Create("rebeca","RESEARCH");var r=RacOrganizationTrainingExerciseV3.Run(plan);
        var modules=r.Modules.ToArray();var idx=Array.FindIndex(modules,m=>m.ModuleId=="SCIENTIFIC_REVIEW");
        var cases=modules[idx].Cases.ToArray();cases[0]=cases[0] with{InputJson="{}",Expected="FORGED",Observed="FORGED"};
        modules[idx]=modules[idx] with{Cases=cases};
        var input=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema=r.Version,plan.PlanId,plan.MemberId,plan.Role,plan.Status,
            Modules=modules.Select(x=>new{x.ModuleId,Cases=x.Cases.Select(c=>new{c.Id,c.InputJson,c.Expected})})
        })));
        var result=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(modules)));
        var proof=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(r.Version+"|"+input+"|"+result)));
        Assert.False(RacOrganizationTrainingExerciseV3.Verify(plan,r with{Modules=modules,InputSha256=input,ResultSha256=result,EvidenceSha256=proof}));
        Assert.False(RacOrganizationTrainingExerciseV3.Verify(plan,r with{Version="RAC_TRAINING_EXERCISE_V2"}));
        Assert.False(RacOrganizationTrainingExerciseV3.Verify(plan,null));
        Assert.False(RacOrganizationTrainingExerciseV3.Verify(RacOrganizationTrainingPolicy.Create("gabriel","QUANTITATIVE_RESEARCH"),r));
        Assert.Throws<ArgumentException>(()=>RacOrganizationTrainingExerciseV3.Run(plan with{RequiredModules=[]}));
        Assert.False(RacOrganizationTrainingExerciseV3.Verify(plan with{PlanId="invalid"},r));
        var market=RacOrganizationTrainingExerciseV3.Run(RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY"));
        Assert.All(market.Modules,m=>{Assert.Equal("NOT_VERIFIED",m.Status);Assert.Empty(m.Cases);});
        var paper=RacOrganizationTrainingExerciseV3.Run(RacOrganizationTrainingPolicy.Create("market-btc","PAPER_TRADING"));
        Assert.Single(paper.Modules.Where(x=>x.Status=="SIMULATED_POLICY_CASES"),m=>m.ModuleId=="HISTORICAL_REPLAY");
        var pending=RacOrganizationTrainingExerciseV3.Run(RacOrganizationTrainingPolicy.Create("virtual-fixture","LEAD_QUANTITATIVE"));
        Assert.Empty(pending.Modules);Assert.Equal("EXECUTOR_HOMOLOGATION_REQUIRED",pending.PlanStatus);
    }
}
