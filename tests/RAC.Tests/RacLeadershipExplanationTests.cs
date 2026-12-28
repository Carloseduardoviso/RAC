using RAC.Application;
using Xunit;

public sealed class RacLeadershipExplanationTests
{
    [Fact]
    public void ExplainsDeactivationReviewWithoutChangingState()
    {
        var evidence=new RacLeadershipPolicy.Evidence(95,95,90,95,false);
        var review=RacLeadershipPolicy.Explain("fixture-leader",false,evidence);
        Assert.Equal("DEACTIVATION_REVIEW",review.Decision);
        Assert.Equal(new[] {"NON_COMPLIANT","RISK_HIGH"},review.Reasons);
        Assert.Equal(evidence,review.DeclaredEvidence);
        Assert.False(review.IndependentEvidenceVerified);
        Assert.False(review.MembershipChangeAuthorized);
        Assert.False(review.TradingAuthorized);
    }

    [Fact]
    public void ExplainsDemotionUsingOnlyApplicableCriteria()
    {
        var evidence=new RacLeadershipPolicy.Evidence(55,50,45,40,true);
        var review=RacLeadershipPolicy.Explain("fixture-leader",false,evidence);
        Assert.Equal("DEMOTION_REVIEW",review.Decision);
        Assert.Equal(new[] {"COMPETENCE_LOW","QUALITY_LOW","COST_EFFICIENCY_LOW","RISK_ELEVATED"},review.Reasons);
        Assert.Equal(review.Decision,RacLeadershipPolicy.Evaluate("fixture-leader",false,evidence));
    }

    [Fact]
    public void FounderReviewTakesPrecedenceOverAdverseScores()
    {
        var review=RacLeadershipPolicy.Explain("ana",false,new(0,0,100,0,false));
        Assert.Equal("ESSENTIAL_REVIEW_REQUIRED",review.Decision);
        Assert.Single(review.Reasons);
        Assert.Equal("ESSENTIAL_OR_FOUNDING_MEMBER",review.Reasons[0]);
        Assert.False(review.MembershipChangeAuthorized);
    }

    [Theory]
    [InlineData(30,30,10,90,true,"REPLACEMENT_REVIEW","COMPETENCE_CRITICAL")]
    [InlineData(90,90,10,90,true,"PROMOTION_REVIEW","DECLARED_CRITERIA_MET")]
    [InlineData(70,70,30,70,true,"RETAIN_REVIEW","NO_OTHER_REVIEW_TRIGGER")]
    public void PreservesRemainingPolicyOutcomes(int c,int q,int r,int cost,bool compliant,string decision,string reason)
    {
        var evidence=new RacLeadershipPolicy.Evidence(c,q,r,cost,compliant);
        var review=RacLeadershipPolicy.Explain("fixture-leader",false,evidence);
        Assert.Equal(decision,review.Decision);
        Assert.Contains(reason,review.Reasons);
        Assert.Equal(decision,RacLeadershipPolicy.Evaluate("fixture-leader",false,evidence));
        Assert.True(review.HumanReviewRequired);
        Assert.False(review.MembershipChangeAuthorized);
    }
}
