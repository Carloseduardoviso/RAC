using System.Security.Cryptography;
using System.Text;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacDeclaredCompetencyReviewTests
{
    private static readonly DateTimeOffset Now=new(2027,1,1,12,0,0,TimeSpan.Zero);
    private static string Digest(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static readonly RacOrganizationTrainingPolicy.Plan Plan=
        RacOrganizationTrainingPolicy.Create("demo-member","MARKET_DISCOVERY");
    private static readonly string Policy=Digest("fictional-policy");
    private sealed record Fixture(RacOrganizationTrainingPolicy.Observation[] Declared,
        RacCompetencyTrainingReview.RegistryMember[] Roster,RacCompetencyCertification.Criterion[] Criteria,
        RacCompetencyCertification.PracticalEvidence[] Details,RacCompetencyCertification.Review[] Reviews,
        RacCompetencyTrainingReview.Nomination[] Nominations);

    private static Fixture Create()
    {
        const string reviewer="demo-reviewer";
        const string reviewerRole="AUDIT";
        var roster=RacOrganization.Leaders.Select(x=>new RacCompetencyTrainingReview.RegistryMember(
            x.Id,x.Role,x.ReportsTo,"REGISTERED")).Append(new("demo-member","MARKET_DISCOVERY","rebeca","REGISTERED"))
            .Append(new(reviewer,reviewerRole,"carlos","ACTIVE")).ToArray();
        var criteria=Plan.RequiredModules.Select(m=>new RacCompetencyCertification.Criterion(
            m,Digest("criterion-"+m),Now.AddDays(-3),16)).ToArray();
        var details=criteria.Select(c=>new RacCompetencyCertification.PracticalEvidence(
            c.ModuleId,Plan.PlanId,Policy,Digest("fixture-"+c.ModuleId),c.CriterionSha256,
            Now.AddDays(-2),"TRAINING_ISOLATED",16,16)).ToArray();
        var reviews=details.Select(p=>new RacCompetencyCertification.Review(
            p.ModuleId,Plan.PlanId,Policy,reviewer,p.EvidenceSha256,p.CriterionSha256,
            Digest("review-"+p.ModuleId),Now.AddDays(-1),true)).ToArray();
        var nominations=criteria.Select(c=>new RacCompetencyTrainingReview.Nomination(
            c.ModuleId,Plan.PlanId,Policy,c.CriterionSha256,reviewer,reviewerRole,
            Now.AddDays(-3),Digest("nomination-"+c.ModuleId))).ToArray();
        var declared=details.Select(p=>new RacOrganizationTrainingPolicy.Observation(
            p.ModuleId,p.EvidenceSha256,true,p.ObservedUtc,p.PlanId)).ToArray();
        return new(declared,roster,criteria,details,reviews,nominations);
    }

    private static RacCompetencyTrainingReview.Report Evaluate(Fixture f)
        =>RacDeclaredCompetencyReview.Evaluate(Plan,Policy,f.Roster,f.Declared,f.Criteria,
            f.Details,f.Reviews,f.Nominations,TimeSpan.FromDays(30),Now);

    [Fact]
    public void CompleteExplicitInputIsOnlyAdvisoryAndOrderIndependent()
    {
        var f=Create();
        var first=Evaluate(f);
        var reversed=Evaluate(f with{Declared=f.Declared.Reverse().ToArray(),Details=f.Details.Reverse().ToArray()});
        Assert.Equal("DECLARED_COMPETENCY_REVIEW_READY",first.Status);
        Assert.Equal(first.Status,reversed.Status);
        Assert.Equal(first.Modules.Select(x=>(x.ModuleId,x.MinimumCatalogCases)),
            reversed.Modules.Select(x=>(x.ModuleId,x.MinimumCatalogCases)));
        Assert.All(first.Modules,x=>Assert.Empty(x.Reasons));
        Assert.All(reversed.Modules,x=>Assert.Empty(x.Reasons));
        AssertNoAuthority(first);
        AssertNoAuthority(reversed);
    }

    [Fact]
    public void MissingExplicitDetailsRemainIncompleteDespitePassDeclarations()
    {
        var f=Create();
        var result=Evaluate(f with{Details=f.Details[..^1]});
        Assert.Equal("COMPETENCY_REVIEW_INCOMPLETE",result.Status);
        Assert.Contains("MISSING_PRACTICAL_EVIDENCE",result.Modules[^1].Reasons);
        AssertNoAuthority(result);
        var noDetails=Evaluate(f with{Details=[],Reviews=[],Nominations=[]});
        Assert.Equal("COMPETENCY_REVIEW_INCOMPLETE",noDetails.Status);
        Assert.All(noDetails.Modules,x=>Assert.Contains("MISSING_PRACTICAL_EVIDENCE",x.Reasons));
        AssertNoAuthority(noDetails);
    }

    [Fact]
    public void AbsentDeclarationDoesNotCreateDetails()
    {
        var f=Create();
        Assert.Throws<ArgumentException>(()=>Evaluate(f with{Declared=f.Declared[..^1]}));
    }

    [Fact]
    public void InconsistentExplicitDetailIdentityIsRejected()
    {
        var f=Create();
        var original=f.Details[0];
        foreach(var inconsistent in new[]{
            original with{PlanId=Digest("other-plan")},
            original with{ModuleId=f.Details[1].ModuleId},
            original with{EvidenceSha256=Digest("unrelated-document")},
            original with{ObservedUtc=original.ObservedUtc.AddSeconds(1)},
            original with{PassedChecks=original.EvaluatedChecks-1}})
        {
            var details=(RacCompetencyCertification.PracticalEvidence[])f.Details.Clone();
            details[0]=inconsistent;
            Assert.Throws<ArgumentException>(()=>Evaluate(f with{Details=details}));
        }
    }

    [Fact]
    public void DuplicateInputCannotBeCountedAsAnotherObservation()
    {
        var f=Create();
        Assert.Throws<ArgumentException>(()=>Evaluate(f with{Declared=f.Declared.Append(f.Declared[0]).ToArray()}));
        Assert.Throws<ArgumentException>(()=>Evaluate(f with{Details=f.Details.Append(f.Details[0]).ToArray()}));
    }

    private static void AssertNoAuthority(RacCompetencyTrainingReview.Report result)
    {
        Assert.False(result.PracticeVerified);
        Assert.False(result.IndependentReviewVerified);
        Assert.False(result.CertificationAuthorized);
        Assert.False(result.CareerAuthorized);
        Assert.False(result.ActivationAuthorized);
        Assert.False(result.TradingAuthorized);
    }
}
