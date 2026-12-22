using RAC.Application;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacOrganizationTrainingExerciseTests
{
    [Fact]
    public void RunsCommonPolicyExercisesButDoesNotAttributeTrainingToAgent()
    {
        var plan=RacOrganizationTrainingPolicy.Create("rebeca","RESEARCH");
        var report=RacOrganizationTrainingExercise.Run(plan);
        Assert.Equal("EXERCISE_SIMULATION_ONLY",report.Mode);
        Assert.Equal(plan.PlanId,report.PlanId);
        Assert.Equal(plan.RequiredModules,report.Modules.Select(x=>x.ModuleId));
        var exercised=report.Modules.Where(x=>x.Status=="SIMULATED_POLICY_CASES").ToArray();
        Assert.Equal(4,exercised.Length);
        Assert.All(exercised,module=>{
            Assert.True(module.Cases.Count>=2);
            Assert.All(module.Cases,x=>{
                Assert.True(x.MatchesExpected);
                using var input=JsonDocument.Parse(x.InputJson);
                Assert.Equal(JsonValueKind.Object,input.RootElement.ValueKind);
            });
        });
        Assert.All(report.Modules.Where(x=>x.Status=="NOT_VERIFIED"),module=>Assert.Empty(module.Cases));
        Assert.Contains(report.Modules,x=>x.ModuleId=="HISTORICAL_REPLAY"&&x.Status=="NOT_VERIFIED");
        Assert.Equal(64,report.InputSha256.Length);
        Assert.Equal(64,report.ResultSha256.Length);
        Assert.Equal(64,report.EvidenceSha256.Length);
        Assert.False(report.AgentExecutionVerified);
        Assert.False(report.TrainingApproved);
        Assert.False(report.ActivationAuthorized);
        Assert.False(report.TradingAuthorized);
        Assert.Equal(report.EvidenceSha256,RacOrganizationTrainingExercise.Run(plan).EvidenceSha256);
        Assert.True(RacOrganizationTrainingExercise.Verify(plan,report));
    }

    [Fact]
    public void VerifierReexecutesAndRejectsRehashedFabricatedResultsAndDifferentPlans()
    {
        var plan=RacOrganizationTrainingPolicy.Create("rebeca","RESEARCH");
        var report=RacOrganizationTrainingExercise.Run(plan);
        var modules=report.Modules.ToArray();
        var cases=modules[0].Cases.ToArray();
        cases[0]=cases[0] with {Observed="FABRICATED",Expected="FABRICATED"};
        modules[0]=modules[0] with {Cases=cases};
        var forgedResult=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(modules)));
        var forgedEvidence=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            "RAC_TRAINING_EXERCISE_V1|"+report.InputSha256+"|"+forgedResult)));
        var forged=report with {Modules=modules,ResultSha256=forgedResult,EvidenceSha256=forgedEvidence};
        Assert.False(RacOrganizationTrainingExercise.Verify(plan,forged));
        Assert.False(RacOrganizationTrainingExercise.Verify(RacOrganizationTrainingPolicy.Create("carlos","RISK"),report));
        Assert.False(RacOrganizationTrainingExercise.Verify(plan,report with {InputSha256=new string('F',64)}));
    }

    [Fact]
    public void RejectsInvalidPlanAndLeavesUnhomologatedCompetencyWithoutExercises()
    {
        var plan=RacOrganizationTrainingPolicy.Create("virtual-new-lead","LEAD_QUANTITATIVE");
        var report=RacOrganizationTrainingExercise.Run(plan);
        Assert.Empty(report.Modules);
        Assert.Equal("EXECUTOR_HOMOLOGATION_REQUIRED",report.PlanStatus);
        Assert.False(report.TrainingApproved);
        Assert.True(RacOrganizationTrainingExercise.Verify(plan,report));
        var original=RacOrganizationTrainingPolicy.Create("rebeca","RESEARCH");
        Assert.Throws<ArgumentException>(()=>RacOrganizationTrainingExercise.Run(original with {RequiredModules=[]}));
        Assert.False(RacOrganizationTrainingExercise.Verify(original with {PlanId=new string('0',64)},report));
        Assert.False(RacOrganizationTrainingExercise.Verify(original,null));
    }

    [Fact]
    public void EvidenceIncludesExplicitPolicyArgumentsAndRepeatRecoveryIsRejected()
    {
        var report=RacOrganizationTrainingExercise.Run(RacOrganizationTrainingPolicy.Create("carlos","RISK"));
        var cases=report.Modules.SelectMany(x=>x.Cases).ToArray();
        using(var input=JsonDocument.Parse(Assert.Single(cases,x=>x.Id=="REAL_SOURCE_DISABLED").InputJson))
            Assert.Equal(JsonValueKind.Null,input.RootElement.GetProperty("State").ValueKind);
        using(var input=JsonDocument.Parse(Assert.Single(cases,x=>x.Id=="OLD_LEASE_FINISH").InputJson))
            Assert.True(input.RootElement.GetProperty("Success").GetBoolean());
        var repeat=Assert.Single(cases,x=>x.Id=="REPEATED_RECOVERY");
        Assert.Equal("REJECTED_INVALID_OPERATION",repeat.Observed);
        Assert.True(repeat.MatchesExpected);
    }
}
