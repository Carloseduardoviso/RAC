using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationTrainingExerciseV5Tests
{
    [Theory]
    [InlineData("carlos","RISK","INDEPENDENT_RISK_VETO","RISK_EVIDENCE_RECONCILIATION")]
    [InlineData("market-btc","PAPER_TRADING","PAPER_SIMULATION_ONLY","VIRTUAL_LEDGER_RECONCILIATION")]
    public void Only_selected_synthetic_guards_and_no_authority(string member,string role,string first,string second)
    {
        var plan=RacOrganizationTrainingPolicy.Create(member,role);
        var report=RacOrganizationTrainingExerciseV5.Run(plan);
        Assert.Equal("RAC_TRAINING_EXERCISE_V5",report.Version);
        Assert.Equal("EXERCISE_SIMULATION_ONLY",report.Mode);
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
        Assert.Equal(report.EvidenceSha256,RacOrganizationTrainingExerciseV5.Run(plan).EvidenceSha256);
        Assert.True(RacOrganizationTrainingExerciseV5.Verify(plan,report));
    }

    [Fact]
    public void Veto_only_diagnostic_and_untrusted_evidence_excluded()
    {
        var cases=RacOrganizationTrainingExerciseV5.Run(RacOrganizationTrainingPolicy.Create("carlos","RISK"))
            .Modules.SelectMany(m=>m.Cases).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        Assert.Equal("RISK_REVIEW_REQUIRED|False",cases["DECLARED_VETO_REQUIRES_REVIEW"].Observed);
        Assert.Equal("INCOMPLETE_REVIEW|False",cases["MISSING_REVIEW_EVIDENCE"].Observed);
        Assert.Equal("INCOMPLETE_REVIEW|False",cases["CONFLICTING_REVIEW_EVIDENCE"].Observed);
        Assert.Equal("INCOMPLETE_REVIEW|False",cases["NO_REVIEW_EVIDENCE"].Observed);
        Assert.Equal("RISK_REVIEW_REQUIRED|True|1|False",cases["CORRELATED_RISK_NOTICE"].Observed);
        Assert.Equal("INCOMPLETE_REVIEW|False|0|False",cases["FOREIGN_RISK_NOTICE_EXCLUDED"].Observed);
        Assert.Equal("INCOMPLETE_REVIEW|False|0|False",cases["STALE_RISK_NOTICE_EXCLUDED"].Observed);
        Assert.Equal("INCOMPLETE_REVIEW|False|0|False",cases["FUTURE_RISK_NOTICE_EXCLUDED"].Observed);
    }

    [Fact]
    public void Paper_guards_report_only_and_ledger_counts_without_fills_or_values()
    {
        var cases=RacOrganizationTrainingExerciseV5.Run(RacOrganizationTrainingPolicy.Create("market-btc","PAPER_TRADING"))
            .Modules.SelectMany(m=>m.Cases).ToDictionary(c=>c.Id,StringComparer.Ordinal);
        Assert.Equal("OK||False",cases["PAPER_PAUSED_TESTNET_DISABLED"].Observed);
        Assert.Equal("CRITICAL|PAPER_RISK_LOCK|False",cases["PAPER_LOCK_DIAGNOSTIC"].Observed);
        Assert.Equal("CRITICAL|TESTNET_UNEXPECTEDLY_ENABLED|False",cases["UNEXPECTED_TESTNET_DIAGNOSTIC"].Observed);
        Assert.Equal("ATTENTION|PAPER_CYCLE_STALE,MONITOR_SAMPLE_STALE|False",cases["STALE_PAPER_MONITOR"].Observed);
        Assert.Equal("NO_CLOSED_TRADES|NO_REALIZED_RETURN",cases["EMPTY_LEDGER_NOT_RETURN"].Observed);
        Assert.Equal("INCOMPLETE_LEDGER|LEDGER_READ_LIMIT_EXCEEDED",cases["LEDGER_READ_CAP"].Observed);
        Assert.Equal("INCONSISTENT_LEDGER|OPEN_POSITION_LEDGER_MISMATCH",cases["MISSING_OPEN_ENTRY"].Observed);
        Assert.Equal("INCONSISTENT_LEDGER|POSITION_LIMIT_INCONSISTENT",cases["POSITION_READ_CAP"].Observed);
        foreach(var c in cases.Values.Where(c=>c.Id is "EMPTY_LEDGER_NOT_RETURN" or "LEDGER_READ_CAP" or "MISSING_OPEN_ENTRY" or "POSITION_READ_CAP"))
        {
            using var input=JsonDocument.Parse(c.InputJson);
            Assert.Equal(new[]{"FillCount","PositionCount"},input.RootElement.EnumerateObject().Select(p=>p.Name));
        }
    }

    [Fact]
    public void Verify_refuses_all_hash_forgery_version_and_cross_plan()
    {
        var plan=RacOrganizationTrainingPolicy.Create("carlos","RISK");var r=RacOrganizationTrainingExerciseV5.Run(plan);
        var modules=r.Modules.ToArray();var idx=Array.FindIndex(modules,m=>m.ModuleId=="INDEPENDENT_RISK_VETO");
        var cases=modules[idx].Cases.ToArray();cases[0]=cases[0] with{InputJson="{}",Expected="FORGED",Observed="FORGED"};
        modules[idx]=modules[idx] with{Cases=cases};
        var input=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema=r.Version,plan.PlanId,plan.MemberId,plan.Role,plan.Status,
            Modules=modules.Select(m=>new{m.ModuleId,Cases=m.Cases.Select(c=>new{c.Id,c.InputJson,c.Expected})})
        })));
        var result=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(modules)));
        var proof=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(r.Version+"|"+input+"|"+result)));
        Assert.False(RacOrganizationTrainingExerciseV5.Verify(plan,r with{Modules=modules,InputSha256=input,ResultSha256=result,EvidenceSha256=proof}));
        Assert.False(RacOrganizationTrainingExerciseV5.Verify(plan,r with{Version="RAC_TRAINING_EXERCISE_V4"}));
        Assert.False(RacOrganizationTrainingExerciseV5.Verify(plan,null));
        Assert.False(RacOrganizationTrainingExerciseV5.Verify(RacOrganizationTrainingPolicy.Create("market-btc","PAPER_TRADING"),r));
        Assert.Throws<ArgumentException>(()=>RacOrganizationTrainingExerciseV5.Run(plan with{RequiredModules=[]}));
        var unrelated=RacOrganizationTrainingExerciseV5.Run(RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY"));
        Assert.All(unrelated.Modules,m=>{Assert.Equal("NOT_VERIFIED",m.Status);Assert.Empty(m.Cases);});
        var pending=RacOrganizationTrainingExerciseV5.Run(RacOrganizationTrainingPolicy.Create("virtual-fixture","LEAD_QUANTITATIVE"));
        Assert.Empty(pending.Modules);Assert.Equal("EXECUTOR_HOMOLOGATION_REQUIRED",pending.PlanStatus);
    }
}
