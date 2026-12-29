using RAC.Application;
using static RAC.Application.RacSyntheticProposalReview;
namespace RAC.Tests;
public sealed class RacSyntheticProposalReviewTests
{
    private static readonly Proposal A=new("demo-a",1000,1500,RiskLabel.Low,"demo-protocol",0.1m,
        [new("demo-observation-a",10m),new("demo-observation-b",10.1m)]);
    private static Report Run(params Proposal[] rows)=>Review("SYNTHETIC_ONLY",rows);
    [Fact]
    public void Reports_declared_benefit_cost_and_repeat_range_without_recommending()
    {
        var r=Run(A);var x=Assert.Single(r.Rows);
        Assert.Equal(500L,x.DeclaredNetBenefitCents);Assert.Equal(RiskLabel.Low,x.DeclaredRisk);
        Assert.Equal(0.1m,x.ObservationRange);Assert.Equal("WITHIN_DECLARED_TOLERANCE",x.Consistency);
        Assert.False(r.ExperimentExecuted);Assert.False(r.DecisionAuthorized);
    }
    [Fact]
    public void Missing_or_single_observation_cannot_establish_consistency()
    {
        Assert.Equal("INSUFFICIENT_OBSERVATIONS",Assert.Single(Run(A with{Observations=[]}).Rows).Consistency);
        var x=Assert.Single(Run(A with{Observations=[new("demo-one",10m)]}).Rows);
        Assert.Null(x.ObservationRange);Assert.Equal("INSUFFICIENT_OBSERVATIONS",x.Consistency);
    }
    [Fact]
    public void Distinguishes_outside_tolerance_and_unknown_benefit()
    {
        var x=Assert.Single(Run(A with{BenefitCents=null,Observations=[new("demo-one",2m),new("demo-two",3m)]}).Rows);
        Assert.Null(x.DeclaredNetBenefitCents);Assert.Equal(1m,x.ObservationRange);
        Assert.Equal("OUTSIDE_DECLARED_TOLERANCE",x.Consistency);
    }
    [Fact]
    public void Output_is_sorted_by_identity_and_digest_stable_under_reordering()
    {
        var b=A with{Id="demo-b",CostCents=20};
        var x=Run(A,b);var y=Run(b,A with{Observations=A.Observations.Reverse().ToArray()});
        Assert.Equal(x.EvidenceSha256,y.EvidenceSha256);
        Assert.Equal("demo-a",y.Rows[0].Id);
        Assert.NotEqual(x.EvidenceSha256,Run(A,b with{CostCents=21}).EvidenceSha256);
    }
    [Fact]
    public void Rejects_nonfictional_mode_and_duplicate_or_invalid_declarations()
    {
        Assert.Throws<ArgumentException>(()=>Review("LIVE",[A]));
        Assert.Throws<ArgumentException>(()=>Run(A,A));
        Assert.Throws<ArgumentException>(()=>Run(A with{Id="real-a"}));
        Assert.Throws<ArgumentException>(()=>Run(A with{Tolerance=-1m}));
        Assert.Throws<ArgumentException>(()=>Run(A with{CostCents=-1}));
        Assert.Throws<ArgumentException>(()=>Run(A with{DeclaredRisk=(RiskLabel)999}));
        Assert.Throws<ArgumentException>(()=>Run(A with{Observations=[new("demo-one",1m),new("demo-one",2m)]}));
    }
}
