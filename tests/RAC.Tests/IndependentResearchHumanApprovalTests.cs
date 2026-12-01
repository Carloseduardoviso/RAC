using RAC.Application;
namespace RAC.Tests;
public sealed class IndependentResearchHumanApprovalTests
{
    [Fact]
    public void ApprovalIsBoundToReviewerCohortEvidenceAndTimeWithoutTradingPermission()
    {
        var now=new DateTimeOffset(2027,6,1,0,0,0,TimeSpan.Zero);
        var rows=Enumerable.Range(0,6).SelectMany(i=>new[]{.0015m,.003m}.Select(c=>new IndependentResearchGate.Evidence(new DateOnly(2026,12,1).AddMonths(i),c,6,30,10,1,false))).ToArray();
        var approval=new IndependentResearchHumanApproval.Evidence(Guid.NewGuid(),"reviewer",IndependentResearchHumanApproval.Digest("cohort",rows),now);
        Assert.False(IndependentResearchHumanApproval.Validate(approval,"reviewer",true,"cohort",rows,now).TradingAuthorized);
        Assert.Equal(approval.CohortDigest,IndependentResearchHumanApproval.Digest("cohort",rows.Reverse().ToArray()));
        Assert.Throws<InvalidOperationException>(()=>IndependentResearchHumanApproval.Validate(approval,"other",true,"cohort",rows,now));
        Assert.Throws<InvalidOperationException>(()=>IndependentResearchHumanApproval.Validate(approval,"reviewer",false,"cohort",rows,now));
        Assert.Throws<InvalidOperationException>(()=>IndependentResearchHumanApproval.Validate(approval,"reviewer",true,"other",rows,now));
        Assert.Throws<InvalidOperationException>(()=>IndependentResearchHumanApproval.Validate(approval,"reviewer",true,"cohort",rows,now.AddMinutes(5).AddTicks(1)));
        Assert.Throws<InvalidOperationException>(()=>IndependentResearchHumanApproval.Validate(approval,"reviewer",true,"cohort",rows,now.AddTicks(-1)));
        rows[0]=rows[0] with {Unresolved=true};
        Assert.Throws<InvalidOperationException>(()=>IndependentResearchHumanApproval.Validate(approval,"reviewer",true,"cohort",rows,now));
        Assert.Throws<InvalidOperationException>(()=>IndependentResearchHumanApproval.Validate(approval with {CohortDigest=IndependentResearchHumanApproval.Digest("cohort",rows)},"reviewer",true,"cohort",rows,now));
    }
}
