using RAC.Application;

namespace RAC.Tests;

public sealed class RacUniversityRetrainingReviewTests
{
    private static readonly DateTimeOffset Now=new(2027,1,15,12,0,0,TimeSpan.Zero);
    private static RacOrganizationTrainingPolicy.Observation Observation(RacOrganizationTrainingPolicy.Plan plan,
        string module,int days,bool passed,string digest)
        =>new(module,digest,passed,Now.AddDays(-days),plan.PlanId);

    [Fact]
    public void Exact_horizon_counts_stale_negative_and_recent_pass_without_granting_authority()
    {
        var plan=RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY");
        var module=plan.RequiredModules[0];
        var result=RacUniversityRetrainingReview.Evaluate(plan,
            [Observation(plan,module,89,true,new string('A',64)),Observation(plan,module,90,false,new string('B',64))],Now);
        Assert.Equal("REVIEW_AND_RETRAINING_RECOMMENDED",result.Status);
        Assert.Equal(plan.RequiredModules,result.Modules.Select(x=>x.ModuleId).ToArray());
        var item=result.Modules[0];
        Assert.Equal(1,item.RecentPassedCount);Assert.Equal(0,item.RecentFailedCount);
        Assert.Equal(0,item.StalePassedCount);Assert.Equal(1,item.StaleFailedCount);
        Assert.Equal("REVIEW_AND_RETRAINING_RECOMMENDED",item.Status);
        Assert.False(result.PracticeVerified);Assert.False(result.IndependentReviewVerified);
        Assert.False(result.CertificationAuthorized);Assert.False(result.CareerAuthorized);
        Assert.False(result.ActivationAuthorized);Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Reused_digest_count_is_case_insensitive_across_modules_and_order_independent()
    {
        var plan=RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY");
        var observations=new[]{Observation(plan,plan.RequiredModules[0],1,true,new string('A',64)),
            Observation(plan,plan.RequiredModules[1],1,true,new string('a',64))};
        var first=RacUniversityRetrainingReview.Evaluate(plan,observations,Now);
        var second=RacUniversityRetrainingReview.Evaluate(plan,observations.Reverse().ToArray(),Now);
        Assert.Equal(first.Modules.ToArray(),second.Modules.ToArray());
        Assert.Equal(1,first.Modules[0].ReusedDigestObservationCount);
        Assert.Equal(1,first.Modules[1].ReusedDigestObservationCount);
        Assert.Equal("REVIEW_AND_RETRAINING_RECOMMENDED",first.Status);
    }

    [Fact]
    public void All_recent_declarations_still_unverified_and_stale_only_distinguished()
    {
        var plan=RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY");
        var all=plan.RequiredModules.Select((m,i)=>Observation(plan,m,1,true,(i+1).ToString("X64"))).ToArray();
        var recent=RacUniversityRetrainingReview.Evaluate(plan,all,Now);
        Assert.Equal("RECENT_DECLARATIONS_UNVERIFIED",recent.Status);
        Assert.All(recent.Modules,x=>Assert.Equal("RECENT_DECLARATIONS_UNVERIFIED",x.Status));
        Assert.False(recent.PracticeVerified);
        var stale=RacUniversityRetrainingReview.Evaluate(plan,[Observation(plan,plan.RequiredModules[0],90,true,new string('D',64))],Now);
        Assert.Equal("STALE_DECLARATIONS",stale.Modules[0].Status);
        Assert.Equal("REVIEW_AND_RETRAINING_RECOMMENDED",stale.Status);
    }

    [Fact]
    public void Invalid_scope_future_digest_and_capacity_are_refused()
    {
        var plan=RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY");
        var valid=Observation(plan,plan.RequiredModules[0],1,true,new string('B',64));
        foreach(var invalid in new[]{valid with {PlanId=new string('A',64)},valid with {ModuleId="OUT_OF_SCOPE"},
            valid with {ObservedUtc=Now.AddSeconds(1)},valid with {EvidenceSha256="BAD"}})
            Assert.Throws<ArgumentException>(()=>RacUniversityRetrainingReview.Evaluate(plan,[invalid],Now));
        Assert.Throws<ArgumentException>(()=>RacUniversityRetrainingReview.Evaluate(plan with {RequiredModules=[]},[],Now));
        Assert.Throws<ArgumentException>(()=>RacUniversityRetrainingReview.Evaluate(plan,Enumerable.Repeat(valid,101).ToArray(),Now));
    }
}
