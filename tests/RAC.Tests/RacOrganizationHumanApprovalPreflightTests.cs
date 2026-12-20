using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationHumanApprovalPreflightTests
{
    private static RacOrganizationHiringPolicy.Recommendation Recommendation()
        =>Assert.Single(RacOrganizationHiringPolicy.Plan(
            new[]{new RacOrganizationDemand.Gap("AUDIT",null,2,1,1)},Guid.NewGuid(),1));

    [Fact]
    public void ValidDeclarationsRemainAdvisoryAndCannotAuthorizeRegistration()
    {
        var recommendation=Recommendation();
        var p=recommendation.Proposal.Id;
        var owner=new RacOrganizationHumanApprovalPreflight.OwnerApproval(
            Guid.NewGuid(),p,"owner-declaration",true);
        var technical=new RacOrganizationHiringReview.Review("rebeca",p,"research-declaration",true);
        var risk=new RacOrganizationHiringReview.Review("carlos",p,"risk-declaration",true);
        var result=RacOrganizationHumanApprovalPreflight.Evaluate(
            recommendation,owner,technical,risk);
        Assert.True(result.ReadyForIndependentVerification);
        Assert.Equal("UNVERIFIED_DECLARATIONS_REVIEW_REQUIRED",result.Reason);
        Assert.False(result.RegistrationAuthorized);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void RejectsOwnerAbsenceMismatchAndReusedEvidence()
    {
        var recommendation=Recommendation();
        var p=recommendation.Proposal.Id;
        var owner=new RacOrganizationHumanApprovalPreflight.OwnerApproval(
            Guid.NewGuid(),p,"owner-reference",true);
        var technical=new RacOrganizationHiringReview.Review("rebeca",p,"research-reference",true);
        var risk=new RacOrganizationHiringReview.Review("carlos",p,"risk-reference",true);
        var badOwners=new RacOrganizationHumanApprovalPreflight.OwnerApproval?[]
        {
            null,owner with {OwnerId=Guid.Empty},owner with {Approved=false},
            owner with {ProposalId="virtual-other"},
            owner with {EvidenceId=" "},owner with {EvidenceId=new string('x',129)},
            owner with {EvidenceId="research-reference"},
            owner with {EvidenceId=" RISK-reference "}
        };
        foreach(var bad in badOwners)
        {
            var result=RacOrganizationHumanApprovalPreflight.Evaluate(
                recommendation,bad,technical,risk);
            Assert.False(result.ReadyForIndependentVerification);
            Assert.False(result.RegistrationAuthorized);
            Assert.False(result.TradingAuthorized);
        }
    }

    [Fact]
    public void IndependentRejectionsPreventPreflight()
    {
        var recommendation=Recommendation();
        var p=recommendation.Proposal.Id;
        var owner=new RacOrganizationHumanApprovalPreflight.OwnerApproval(
            Guid.NewGuid(),p,"owner-reference",true);
        var technical=new RacOrganizationHiringReview.Review("rebeca",p,"research-reference",true);
        var risk=new RacOrganizationHiringReview.Review("carlos",p,"risk-reference",true);
        foreach(var (t,r) in new[]{
            (technical with {Approved=false},risk),
            (technical,risk with {Approved=false}),
            (technical with {EvidenceId="risk-reference"},risk),
            (technical with {ProposalId="virtual-other"},risk)})
        {
            var result=RacOrganizationHumanApprovalPreflight.Evaluate(
                recommendation,owner,t,r);
            Assert.False(result.ReadyForIndependentVerification);
            Assert.False(result.RegistrationAuthorized);
            Assert.False(result.TradingAuthorized);
        }
    }
}
