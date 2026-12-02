using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationHiringReviewTests
{
    private static RacOrganizationHiringPolicy.Recommendation Recommendation()
        =>Assert.Single(RacOrganizationHiringPolicy.Plan(
            new[]{new RacOrganizationDemand.Gap("AUDIT",null,2,1,1)},Guid.NewGuid(),1));

    [Theory]
    [InlineData(true,true)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(false,false)]
    public void RequiresBothApprovals(bool technical,bool risk)
    {
        var r=Recommendation();
        var decision=RacOrganizationHiringReview.Evaluate(r,
            new("rebeca",r.Proposal.Id,"technical-evidence",technical),
            new("carlos",r.Proposal.Id,"risk-evidence",risk));
        Assert.Equal(technical&&risk,decision.EligibleForRegistration);
        Assert.False(decision.TradingAuthorized);
    }

    [Fact]
    public void RejectsMissingOrMismatchedEvidence()
    {
        var r=Recommendation();
        var t=new RacOrganizationHiringReview.Review("rebeca",r.Proposal.Id,"technical-evidence",true);
        var k=new RacOrganizationHiringReview.Review("carlos",r.Proposal.Id,"risk-evidence",true);
        foreach(var decision in new[]{
            RacOrganizationHiringReview.Evaluate(r,null,k),
            RacOrganizationHiringReview.Evaluate(r,t,null),
            RacOrganizationHiringReview.Evaluate(r,t with {ReviewerId="ana"},k),
            RacOrganizationHiringReview.Evaluate(r,t,k with {ProposalId="virtual-other"}),
            RacOrganizationHiringReview.Evaluate(r,t with {EvidenceId=" "},k),
            RacOrganizationHiringReview.Evaluate(r,t,k with {EvidenceId=new string('x',129)})})
        {
            Assert.False(decision.EligibleForRegistration);
            Assert.False(decision.TradingAuthorized);
        }
    }

    [Fact]
    public void RejectsTamperedRecommendation()
    {
        var r=Recommendation();
        var t=new RacOrganizationHiringReview.Review("rebeca",r.Proposal.Id,"technical-evidence",true);
        var k=new RacOrganizationHiringReview.Review("carlos",r.Proposal.Id,"risk-evidence",true);
        foreach(var changed in new[]{r with {RequiresRiskReview=false},
            r with {RequiresResearchReview=false},r with {Reason="OTHER"},
            r with {Proposal=r.Proposal with {TradingAuthorized=true}},
            r with {Proposal=r.Proposal with {State="REGISTERED"}}})
        {
            var decision=RacOrganizationHiringReview.Evaluate(changed,t,k);
            Assert.False(decision.EligibleForRegistration);
            Assert.False(decision.TradingAuthorized);
        }
    }
}