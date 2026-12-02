using RAC.Application;

namespace RAC.Tests;

public sealed class RacOrganizationHiringPolicyTests
{
    private static readonly Guid Evaluation=Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static RacOrganizationDemand.Gap Gap(string role="AUDIT",string? asset=null,long missing=2)
        =>new(role,asset,5,1,missing);

    [Fact]
    public void PlansDeterministicallyWithinBudgetWithoutAuthorization()
    {
        var gaps=new[]{Gap(),Gap("MARKET_DISCOVERY",missing:3)};
        var plan=RacOrganizationHiringPolicy.Plan(gaps,Evaluation,4);
        Assert.Equal(4,plan.Count);
        Assert.Equal(plan.ToArray(),RacOrganizationHiringPolicy.Plan(gaps.Reverse(),Evaluation,4).ToArray());
        Assert.Equal(4,plan.Select(x=>x.Proposal.Id).Distinct().Count());
        Assert.All(plan.Take(3),x=>Assert.Equal("MARKET_DISCOVERY",x.Proposal.Role));
        Assert.All(plan,x=>{
            Assert.False(x.Proposal.TradingAuthorized);
            Assert.Equal("PENDING_HOMOLOGATION",x.Proposal.State);
            Assert.True(x.RequiresResearchReview);
            Assert.True(x.RequiresRiskReview);
            Assert.Equal("CAPACITY_GAP",x.Reason);
        });
    }

    [Fact]
    public void NormalizesAssetAndRejectsDuplicateGaps()
    {
        var gap=Gap("PAPER_TRADING"," btc ");
        Assert.Equal("BTC",Assert.Single(RacOrganizationHiringPolicy.Plan(new[]{gap},Evaluation,1)).Proposal.Asset);
        Assert.Throws<ArgumentException>(()=>RacOrganizationHiringPolicy.Plan(new[]{gap,Gap("PAPER_TRADING","BTC")},Evaluation,2));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void RejectsInvalidBudget(int budget)
        =>Assert.Throws<ArgumentOutOfRangeException>(()=>RacOrganizationHiringPolicy.Plan(new[]{Gap()},Evaluation,budget));

    [Fact]
    public void RejectsInvalidEvidenceAndSupportsZeroBudget()
    {
        Assert.Empty(RacOrganizationHiringPolicy.Plan(new[]{Gap()},Evaluation,0));
        Assert.Empty(RacOrganizationHiringPolicy.Plan(Array.Empty<RacOrganizationDemand.Gap>(),Evaluation,10));
        Assert.Throws<ArgumentException>(()=>RacOrganizationHiringPolicy.Plan(new[]{Gap(missing:5)},Evaluation,1));
        Assert.Throws<ArgumentException>(()=>RacOrganizationHiringPolicy.Plan(new[]{Gap("UNKNOWN")},Evaluation,1));
        Assert.Throws<ArgumentException>(()=>RacOrganizationHiringPolicy.Plan(new[]{Gap()},Guid.Empty,1));
    }
}