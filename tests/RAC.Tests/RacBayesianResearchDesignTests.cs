using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacBayesianResearchDesignTests
{
    private static readonly DateTimeOffset Frozen=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset TrainStart=Frozen.AddDays(1);
    private static readonly DateTimeOffset TrainEnd=TrainStart.AddDays(30);
    private static readonly DateTimeOffset Holdout=TrainEnd.AddDays(30);
    private static readonly DateTimeOffset Now=TrainEnd.AddDays(10);
    private static ResearchExperimentPlan.Row[] Pool()=>ResearchExperimentPlan.Build(["SIMUSDT"])
        .Where(row=>row.Parameters.SlippagePctPerSide==.05m &&
            row.Parameters.TemplateId=="MA_CROSS_V1" && row.Parameters.FastPeriod==12).ToArray();
    private static RacBayesianResearchDesign.Protocol Plan(int budget=2)=>
        RacBayesianResearchDesign.Create(Pool(),new string('A',64),Frozen,TrainStart,TrainEnd,Holdout,budget);
    private static RacBayesianResearchDesign.Trial Observe(RacBayesianResearchDesign.Protocol p,string candidate,
        int offset=1,decimal baseline=.8m,decimal stress=.4m,char evidence='B')=>
        new(p.Id,candidate,TrainStart,TrainEnd,TrainEnd.AddDays(offset),TrainEnd.AddDays(offset).AddHours(1),
            new string(evidence,64),new string((char)(evidence+1),64),baseline,stress);

    [Fact]
    public void Preregistration_is_order_and_offset_invariant_and_binds_cost_pairs()
    {
        var p=Plan();
        var reordered=RacBayesianResearchDesign.Create(Pool().Reverse().ToArray(),new string('A',64),
            Frozen.ToOffset(TimeSpan.FromHours(-4)),TrainStart,TrainEnd,Holdout,2);
        Assert.Equal(p.Id,reordered.Id);
        Assert.Equal(2,p.Candidates.Count);
        Assert.All(p.Candidates,c=>
        {
            Assert.Equal(ResearchExperimentIdentity.Create(c.Baseline),c.Id);
            Assert.Equal(c.Baseline.Parameters with {SlippagePctPerSide=.20m},c.Stress.Parameters);
            Assert.False(c.Baseline.Parameters.TradingAuthorized);
            Assert.False(c.Stress.Parameters.TradingAuthorized);
        });
        Assert.NotEqual(p.Id,Plan(1).Id);
    }

    [Fact]
    public void Posterior_uses_stress_minimum_and_exact_one_observation_formula()
    {
        var p=Plan();
        var first=RacBayesianResearchDesign.Assess(p,p.Id,[],TrainEnd);
        Assert.Equal("SYNTHETIC_EXPERIMENT_ONLY",first.Status);
        Assert.Equal(p.Candidates[0].Id,first.NextCandidateId);
        Assert.Equal(4,first.RemainingCostEvaluations);
        Assert.All(first.Untried,x=>{Assert.Equal(0d,x.PosteriorMean);Assert.Equal(1d,x.PosteriorVariance);});
        var second=RacBayesianResearchDesign.Assess(p,p.Id,[Observe(p,first.NextCandidateId!)],Now);
        Assert.NotEqual(first.NextCandidateId,second.NextCandidateId);
        var row=Assert.Single(second.Untried);
        var k=Math.Exp(-.5d);
        Assert.Equal(.4d*k/1.25d,row.PosteriorMean,10);
        Assert.Equal(1d-k*k/1.25d,row.PosteriorVariance,10);
        Assert.Equal(row.PosteriorMean+Math.Sqrt(row.PosteriorVariance),row.AcquisitionScore,10);
        Assert.Equal(2,second.RemainingCostEvaluations);
        var repeated=RacBayesianResearchDesign.Assess(p,p.Id,[Observe(p,first.NextCandidateId!)],Now);
        Assert.Equal(second.EvidenceSha256,repeated.EvidenceSha256);
        Assert.False(second.TradingAuthorized);
        Assert.False(second.ExecutionAuthorized);
        Assert.False(second.PromotionAuthorized);
        Assert.False(second.ScientificValidated);
        Assert.False(second.IndependentEvidenceAuthenticated);
        Assert.False(second.HoldoutEvaluated);
    }

    [Fact]
    public void Refuses_future_holdout_missing_or_unregistered_trial_identity()
    {
        var p=Plan();
        var a=RacBayesianResearchDesign.Assess(p,p.Id,[],TrainEnd).NextCandidateId!;
        var trial=Observe(p,a);
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[trial with {TrainingEndUtc=Holdout}],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[trial with {AvailableUtc=Now.AddSeconds(1)}],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[trial with {StressEvidenceSha256=""}],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[trial with {CandidateId=p.Candidates[1].Id}],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[trial with {ProtocolId=new string('9',64)}],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,new string('9',64),[],Now));
    }

    [Fact]
    public void Budget_stops_search_and_rejects_excess_duplicates_or_reused_evidence()
    {
        var p=Plan();
        var id1=RacBayesianResearchDesign.Assess(p,p.Id,[],TrainEnd).NextCandidateId!;
        var t1=Observe(p,id1);
        var id2=RacBayesianResearchDesign.Assess(p,p.Id,[t1],Now).NextCandidateId!;
        var t2=Observe(p,id2,2,evidence:'D');
        var end=RacBayesianResearchDesign.Assess(p,p.Id,[t1,t2],Now);
        Assert.Equal("BUDGET_EXHAUSTED",end.Status);
        Assert.Null(end.NextCandidateId);
        Assert.Equal(0,end.RemainingCostEvaluations);
        Assert.Empty(end.Untried);
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[t1,t2,t1],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[t1,t1],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[t1,t2 with {BaselineEvidenceSha256=t1.StressEvidenceSha256}],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[t1,t2 with {CompletedUtc=t1.CompletedUtc}],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p,p.Id,[t1,t2 with {StressUtility=1.01m}],Now));
    }

    [Fact]
    public void Closed_holdout_and_pretraining_have_no_next_experiment()
    {
        var p=Plan();
        Assert.Equal("TRAINING_NOT_CLOSED",RacBayesianResearchDesign.Assess(p,p.Id,[],TrainEnd.AddSeconds(-1)).Status);
        var closed=RacBayesianResearchDesign.Assess(p,p.Id,[],Holdout);
        Assert.Equal("HOLDOUT_SEALED",closed.Status);
        Assert.Null(closed.NextCandidateId);
        Assert.Empty(closed.Untried);
    }

    [Fact]
    public void Protocol_rejects_nonplan_rows_invalid_windows_empty_or_tampered_pool()
    {
        var rows=Pool();
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Create([rows[0],rows[0]],new string('A',64),Frozen,TrainStart,TrainEnd,Holdout,2));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Create(rows,new string('A',64),TrainStart,TrainStart,TrainEnd,Holdout,2));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Create(rows,new string('A',64),Frozen,TrainStart,TrainEnd,TrainEnd,2));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Create(rows,new string('A',64),Frozen,TrainStart,TrainEnd,Holdout,3));
        var p=Plan();
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p with {Budget=1},p.Id,[],Now));
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p with {Candidates=p.Candidates.Reverse().ToArray()},p.Id,[],Now));
        var invalid=rows[0] with {Parameters=rows[0].Parameters with {TradingAuthorized=true}};
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Create([invalid],new string('A',64),Frozen,TrainStart,TrainEnd,Holdout,1));
    }

    [Fact]
    public void Full_plan_is_deterministic_bounded_and_numerically_stable()
    {
        var rows=ResearchExperimentPlan.Build(["SIMUSDT"]).Where(r=>r.Parameters.SlippagePctPerSide==.05m).ToArray();
        Assert.Equal(12,rows.Length);
        var p=RacBayesianResearchDesign.Create(rows,new string('A',64),Frozen,TrainStart,TrainEnd,Holdout,12);
        var history=new List<RacBayesianResearchDesign.Trial>();
        var seen=new HashSet<string>();
        var at=TrainEnd;
        for(int i=0;i<12;i++)
        {
            var result=RacBayesianResearchDesign.Assess(p,p.Id,history,at);
            Assert.Equal(24-2*i,result.RemainingCostEvaluations);
            Assert.NotNull(result.NextCandidateId);
            Assert.True(seen.Add(result.NextCandidateId!));
            Assert.Equal(12-i,result.Untried.Count);
            Assert.All(result.Untried,e=>
            {
                Assert.True(double.IsFinite(e.PosteriorMean));
                Assert.InRange(e.PosteriorVariance,0d,1d);
                Assert.True(double.IsFinite(e.AcquisitionScore));
            });
            var again=RacBayesianResearchDesign.Assess(p,p.Id,history,at);
            Assert.Equal(result.EvidenceSha256,again.EvidenceSha256);
            Assert.Equal(result.NextCandidateId,again.NextCandidateId);
            Assert.Equal(result.Untried.ToArray(),again.Untried.ToArray());
            var completed=at.AddMinutes(1);
            at=completed.AddMinutes(1);
            history.Add(new(p.Id,result.NextCandidateId!,TrainStart,TrainEnd,completed,at,
                (i*2+1).ToString("X64",System.Globalization.CultureInfo.InvariantCulture),
                (i*2+2).ToString("X64",System.Globalization.CultureInfo.InvariantCulture),
                i%2==0?1m:-.25m,i%3==0?-1m:.25m));
        }
        var end=RacBayesianResearchDesign.Assess(p,p.Id,history,at);
        Assert.Equal("BUDGET_EXHAUSTED",end.Status);
        Assert.Equal(12,seen.Count);
        Assert.Equal(0,end.RemainingCostEvaluations);
        Assert.False(end.HoldoutEvaluated);
    }

    [Fact]
    public void Other_templates_keep_prior_and_nonfictional_symbol_is_rejected()
    {
        var candidates=ResearchExperimentPlan.Build(["SIMUSDT"]).Where(r=>r.Parameters.SlippagePctPerSide==.05m)
            .GroupBy(r=>r.Parameters.TemplateId).Take(2).Select(g=>g.First()).ToArray();
        var p=RacBayesianResearchDesign.Create(candidates,new string('A',64),Frozen,TrainStart,TrainEnd,Holdout,2);
        var first=RacBayesianResearchDesign.Assess(p,p.Id,[],TrainEnd);
        var result=RacBayesianResearchDesign.Assess(p,p.Id,[Observe(p,first.NextCandidateId!)],Now);
        var other=Assert.Single(result.Untried);
        Assert.Equal(0d,other.PosteriorMean);
        Assert.Equal(1d,other.PosteriorVariance);
        var real=ResearchExperimentPlan.Build(["BTCUSDT"]).First(r=>r.Parameters.SlippagePctPerSide==.05m);
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Create([real],new string('A',64),Frozen,TrainStart,TrainEnd,Holdout,1));
        var changed=p.Candidates.ToArray();
        changed[0]=changed[0] with {Stress=changed[0].Baseline};
        Assert.Throws<ArgumentException>(()=>RacBayesianResearchDesign.Assess(p with {Candidates=changed},p.Id,[],Now));
    }
}
