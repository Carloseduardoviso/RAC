using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationTrainingPolicyTests
{
    [Fact]
    public void EveryInitialAgentHasIndividualResearchOnlyTrainingAndNoExecutorAuthorization()
    {
        var plans=RacOrganization.All.Select(a=>RacOrganizationTrainingPolicy.Create(a.Id,a.Role)).ToArray();
        Assert.Equal(21,plans.Length);
        Assert.Equal(21,plans.Select(x=>x.PlanId).Distinct().Count());
        Assert.All(plans,p=>{
            Assert.Equal("TRAINING_REQUIRED",p.Status);
            Assert.Contains("SECURITY_AND_SCOPE",p.RequiredModules);
            Assert.Contains("RISK_AND_EMERGENCY_STOP",p.RequiredModules);
            Assert.Contains("RECOVERY_AND_IDEMPOTENCY",p.RequiredModules);
            Assert.Contains("COLLECTIVE_MEMORY_PROVENANCE",p.RequiredModules);
            Assert.False(p.ActivationAuthorized);
            Assert.False(p.TradingAuthorized);
        });
        Assert.Contains("HISTORICAL_REPLAY",plans.Single(x=>x.MemberId=="gabriel").RequiredModules);
        Assert.Contains("PAPER_SIMULATION_ONLY",plans.Single(x=>x.MemberId=="market-btc").RequiredModules);
        var unknown=RacOrganizationTrainingPolicy.Create("virtual-new","NEW_COMPETENCY");
        Assert.Equal("EXECUTOR_HOMOLOGATION_REQUIRED",unknown.Status);
        Assert.Empty(unknown.RequiredModules);
        Assert.False(unknown.ActivationAuthorized);
    }

    [Fact]
    public void EvidenceCoverageRejectionAndRetrainingNeverActivateAgents()
    {
        var plan=RacOrganizationTrainingPolicy.Create("gabriel","QUANTITATIVE_RESEARCH");
        var now=new DateTimeOffset(2026,12,22,12,0,0,TimeSpan.Zero);
        var observations=plan.RequiredModules.Select((m,i)=>new RacOrganizationTrainingPolicy.Observation(m,
            (i+1).ToString("X64"),true,now,plan.PlanId)).ToArray();
        var complete=RacOrganizationTrainingPolicy.Assess(plan,observations,now);
        Assert.Equal("INDEPENDENT_REVIEW_REQUIRED",complete.Status);
        Assert.Equal(plan.RequiredModules.Count,complete.PassedModules);
        Assert.False(complete.ActivationAuthorized);
        Assert.False(complete.TradingAuthorized);
        Assert.Equal("TRAINING_INCOMPLETE",RacOrganizationTrainingPolicy.Assess(plan,observations.Skip(1).ToArray(),now).Status);
        var failed=observations.ToArray();failed[0]=failed[0] with {Passed=false};
        Assert.Equal("RETRAINING_REQUIRED",RacOrganizationTrainingPolicy.Assess(plan,failed,now).Status);
        var duplicate=observations.ToArray();duplicate[1]=duplicate[1] with {EvidenceSha256=duplicate[0].EvidenceSha256};
        Assert.Equal("INVALID_EVIDENCE",RacOrganizationTrainingPolicy.Assess(plan,duplicate,now).Status);
        var future=observations.ToArray();future[0]=future[0] with {ObservedUtc=now.AddSeconds(1)};
        Assert.Equal("INVALID_EVIDENCE",RacOrganizationTrainingPolicy.Assess(plan,future,now).Status);
        var rebound=observations.ToArray();rebound[0]=rebound[0] with {PlanId=new string('F',64)};
        Assert.Equal("INVALID_EVIDENCE",RacOrganizationTrainingPolicy.Assess(plan,rebound,now).Status);
        var tampered=plan with {RequiredModules=[]};
        Assert.Equal("INVALID_PLAN",RacOrganizationTrainingPolicy.Assess(tampered,[],now).Status);
    }
}
