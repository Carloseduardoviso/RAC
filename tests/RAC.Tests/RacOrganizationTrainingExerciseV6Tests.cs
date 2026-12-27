using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationTrainingExerciseV6Tests
{
    [Theory]
    [InlineData("rafael","CAPITAL_ANALYSIS","ADVISORY_ONLY_CAPACITY","LEDGER_RECONCILIATION")]
    [InlineData("samuel","LIQUIDITY_COST_ANALYSIS","LIQUIDITY_EVIDENCE","COST_RECONCILIATION")]
    public void Exact_specializations_execute_four_policy_cases_per_module(string member,string role,string first,string second)
    {
        var plan=RacOrganizationTrainingPolicy.Create(member,role);
        var r=RacOrganizationTrainingExerciseV6.Run(plan);
        Assert.Equal("RAC_TRAINING_EXERCISE_V6",r.Version);
        Assert.Equal("EXERCISE_SIMULATION_ONLY",r.Mode);
        Assert.Equal(plan.PlanId,r.PlanId);
        Assert.Equal(plan.Status,r.PlanStatus);
        Assert.Equal(plan.RequiredModules,r.Modules.Select(x=>x.ModuleId));
        Assert.Equal(new[]{first,second},r.Modules.Where(x=>x.Status=="SIMULATED_POLICY_CASES").Select(x=>x.ModuleId));
        Assert.All(r.Modules.Where(x=>x.Status=="NOT_VERIFIED"),x=>Assert.Empty(x.Cases));
        Assert.All(r.Modules.Where(x=>x.Cases.Count>0),x=>
        {
            Assert.Equal(4,x.Cases.Count);
            Assert.All(x.Cases,c=>
            {
                Assert.True(c.MatchesExpected);
                using var input=JsonDocument.Parse(c.InputJson);
                Assert.Equal(JsonValueKind.Object,input.RootElement.ValueKind);
            });
        });
        Assert.Equal(8,r.Modules.SelectMany(x=>x.Cases).Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.False(r.AgentExecutionVerified);
        Assert.False(r.TrainingApproved);
        Assert.False(r.CertificationAuthorized);
        Assert.False(r.ActivationAuthorized);
        Assert.False(r.TradingAuthorized);
        Assert.True(RacOrganizationTrainingExerciseV6.Verify(plan,r));
        Assert.Equal(r.EvidenceSha256,RacOrganizationTrainingExerciseV6.Run(plan).EvidenceSha256);
    }

    [Fact]
    public void Capital_cases_check_reconciled_capacity_lock_and_fill_accounting()
    {
        var cases=RacOrganizationTrainingExerciseV6.Run(RacOrganizationTrainingPolicy.Create("rafael","CAPITAL_ANALYSIS"))
            .Modules.SelectMany(x=>x.Cases).ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var expected=new Dictionary<string,string>{
            ["CAPITAL_RECONCILED_CEILING"]="ANALYSIS_ONLY|True|False",
            ["CAPITAL_RISK_LOCK_ZERO"]="RISK_LOCKED|True|False",
            ["CAPITAL_LEDGER_MISMATCH_ZERO"]="RECONCILIATION_REQUIRED|True|False",
            ["CAPITAL_DEPOSIT_NOT_PROFIT"]="ANALYSIS_ONLY|True|False",
            ["LEDGER_NET_FEES_ONCE"]="RECONCILED_CLOSED_TRADES|True",
            ["LEDGER_NET_MISMATCH"]="INCONSISTENT_LEDGER|REALIZED_PNL_MISMATCH",
            ["LEDGER_UNMATCHED_EXIT"]="INCONSISTENT_LEDGER|UNMATCHED_OR_INCOMPLETE_EXIT",
            ["LEDGER_DUPLICATE_FILL"]="INCONSISTENT_LEDGER|INVALID_OR_DUPLICATE_FILL"
        };
        Assert.Equal(expected.OrderBy(x=>x.Key),cases.Select(x=>new KeyValuePair<string,string>(x.Key,x.Value.Observed)).OrderBy(x=>x.Key));
    }

    [Fact]
    public void Liquidity_cases_check_actual_depth_cost_and_no_fabricated_fill()
    {
        var cases=RacOrganizationTrainingExerciseV6.Run(RacOrganizationTrainingPolicy.Create("samuel","LIQUIDITY_COST_ANALYSIS"))
            .Modules.SelectMany(x=>x.Cases).ToDictionary(x=>x.Id,StringComparer.Ordinal);
        var expected=new Dictionary<string,string>{
            ["LIQUIDITY_DEPTH_RESEARCH"]="RESEARCH_ONLY|False",
            ["LIQUIDITY_DEPTH_INSUFFICIENT"]="INSUFFICIENT_DEPTH|False",
            ["LIQUIDITY_EXCESSIVE_IMPACT"]="EXCESSIVE_IMPACT|False",
            ["LIQUIDITY_DUPLICATE_QUANTITY"]="REJECTED_ARGUMENT",
            ["LIQUIDITY_EXCESSIVE_COST"]="EXCESSIVE_COST|False",
            ["COST_HIGHER_FEE_WORSENS"]="True|False",
            ["COST_ZERO_VOLUME_NO_FILL"]="True|False",
            ["COST_PARTIAL_FILL_RECONCILES"]="True|False"
        };
        Assert.Equal(expected.OrderBy(x=>x.Key),cases.Select(x=>new KeyValuePair<string,string>(x.Key,x.Value.Observed)).OrderBy(x=>x.Key));
    }

    [Fact]
    public void Replay_refuses_mutation_even_with_recomputed_hashes_and_cross_plan()
    {
        var plan=RacOrganizationTrainingPolicy.Create("rafael","CAPITAL_ANALYSIS");
        var r=RacOrganizationTrainingExerciseV6.Run(plan);
        var modules=r.Modules.ToArray();
        var idx=Array.FindIndex(modules,m=>m.ModuleId=="ADVISORY_ONLY_CAPACITY");
        var cases=modules[idx].Cases.ToArray();
        cases[0]=cases[0] with{InputJson="{}",Expected="FORGED",Observed="FORGED"};
        modules[idx]=modules[idx] with{Cases=cases};
        var input=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema=r.Version,plan.PlanId,plan.MemberId,plan.Role,plan.Status,
            Modules=modules.Select(m=>new{m.ModuleId,Cases=m.Cases.Select(c=>new{c.Id,c.InputJson,c.Expected})})
        })));
        var result=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(modules)));
        var proof=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(r.Version+"|"+input+"|"+result)));
        Assert.False(RacOrganizationTrainingExerciseV6.Verify(plan,r with{Modules=modules,InputSha256=input,ResultSha256=result,EvidenceSha256=proof}));
        Assert.False(RacOrganizationTrainingExerciseV6.Verify(plan,r with{Version="RAC_TRAINING_EXERCISE_V5"}));
        Assert.False(RacOrganizationTrainingExerciseV6.Verify(plan,null));
        Assert.False(RacOrganizationTrainingExerciseV6.Verify(RacOrganizationTrainingPolicy.Create("samuel","LIQUIDITY_COST_ANALYSIS"),r));
        Assert.Throws<ArgumentException>(()=>RacOrganizationTrainingExerciseV6.Run(plan with{RequiredModules=[]}));
        var unrelated=RacOrganizationTrainingExerciseV6.Run(RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY"));
        Assert.All(unrelated.Modules,m=>{Assert.Equal("NOT_VERIFIED",m.Status);Assert.Empty(m.Cases);});
        var pending=RacOrganizationTrainingExerciseV6.Run(RacOrganizationTrainingPolicy.Create("fixture-unknown","LEAD_QUANTITATIVE"));
        Assert.Empty(pending.Modules);
        Assert.Equal("EXECUTOR_HOMOLOGATION_REQUIRED",pending.PlanStatus);
    }

    [Theory]
    [InlineData("rafael","CAPITAL_ANALYSIS","ADVISORY_ONLY_CAPACITY","LEDGER_RECONCILIATION")]
    [InlineData("samuel","LIQUIDITY_COST_ANALYSIS","LIQUIDITY_EVIDENCE","COST_RECONCILIATION")]
    public void Central_rubric_covers_v6_and_known_artifact_guard(string member,string role,string first,string second)
    {
        var plan=RacOrganizationTrainingPolicy.Create(member,role);
        var catalog=RacCompetencyTrainingReview.DescribeCurriculum(plan);
        foreach(var id in new[]{first,second})
        {
            var module=Assert.Single(catalog,x=>x.ModuleId==id);
            Assert.Equal(4,module.MinimumCatalogCases);
            Assert.Equal("RUBRIC_FLOOR_ONLY",module.CatalogStatus);
        }
        var r=RacOrganizationTrainingExerciseV6.Run(plan);
        var now=new DateTimeOffset(2026,12,23,0,0,0,TimeSpan.Zero);
        foreach(var hash in new[]{r.InputSha256,r.ResultSha256,r.EvidenceSha256})
            foreach(var value in new[]{hash,hash.ToLowerInvariant()})
                foreach(var passed in new[]{true,false})
                    Assert.True(RacCompetencyTrainingReview.ContainsKnownSimulationArtifact(plan,
                        [new(first,value,passed,now,plan.PlanId)]));
        Assert.False(RacCompetencyTrainingReview.ContainsKnownSimulationArtifact(plan,
            [new(first,new string('F',64),true,now,plan.PlanId)]));
    }
}
