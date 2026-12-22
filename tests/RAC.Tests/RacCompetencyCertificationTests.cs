using RAC.Application;

namespace RAC.Tests;

public sealed class RacCompetencyCertificationTests
{
    private static readonly DateTimeOffset Now=DateTimeOffset.Parse("2026-12-22T13:00:00Z");
    private static readonly string Policy=new('A',64);
    private static readonly RacOrganizationTrainingPolicy.Plan Plan=RacOrganizationTrainingPolicy.Create("virtual-a","MARKET_DISCOVERY");

    private static (RacCompetencyCertification.Criterion[] Criteria,RacCompetencyCertification.PracticalEvidence[] Evidence,
        RacCompetencyCertification.Review[] Reviews) Fixture(DateTimeOffset? observed=null)
    {
        var at=observed??Now.AddDays(-2);
        var criteria=Plan.RequiredModules.Select((module,i)=>new RacCompetencyCertification.Criterion(module,
            new string("123456789"[i],64),at.AddDays(-1),3)).ToArray();
        var evidence=criteria.Select((c,i)=>new RacCompetencyCertification.PracticalEvidence(c.ModuleId,Plan.PlanId,Policy,
            new string("ABCDEF123"[i],64),c.CriterionSha256,at,"TRAINING_ISOLATED",3,3)).ToArray();
        var reviews=evidence.Select((e,i)=>new RacCompetencyCertification.Review(e.ModuleId,Plan.PlanId,Policy,
            "reviewer",e.EvidenceSha256,e.CriterionSha256,new string('0',63)+"123456789"[i],at.AddHours(1),true)).ToArray();
        return(criteria,evidence,reviews);
    }

    [Fact]
    public void Complete_declared_practical_evidence_is_only_review_ready_and_expires()
    {
        var f=Fixture();
        var r=RacCompetencyCertification.Evaluate(Plan,Policy,f.Criteria,f.Evidence,f.Reviews,TimeSpan.FromDays(30),Now);
        Assert.Equal("DECLARED_CERTIFICATION_REVIEW_READY",r.Status);
        Assert.Equal("INDEPENDENT_REVIEW_REQUIRED",r.TrainingStatus);
        Assert.Equal(Now.AddDays(28),r.ValidUntilUtc);
        Assert.False(r.CertificationAuthorized);
        Assert.False(r.IndependentEvidenceVerified);
        Assert.False(r.ActivationAuthorized);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void Simulation_or_failed_practical_checks_requires_retraining()
    {
        var f=Fixture();
        f.Evidence[0]=f.Evidence[0] with{Environment="SIMULATION_ONLY",PassedChecks=2};
        var r=RacCompetencyCertification.Evaluate(Plan,Policy,f.Criteria,f.Evidence,f.Reviews,TimeSpan.FromDays(30),Now);
        Assert.NotEqual("DECLARED_CERTIFICATION_REVIEW_READY",r.Status);
        Assert.Contains("ISOLATED_PRACTICE_REQUIRED",r.Reasons);
        Assert.Contains("PRACTICAL_CRITERIA_NOT_MET",r.Reasons);
    }

    [Fact]
    public void Policy_change_requires_reassessment_even_when_everything_passed()
    {
        var f=Fixture();
        var r=RacCompetencyCertification.Evaluate(Plan,new string('B',64),f.Criteria,f.Evidence,f.Reviews,TimeSpan.FromDays(30),Now);
        Assert.Equal("RETRAINING_REQUIRED",r.Status);
        Assert.Contains("POLICY_VERSION_CHANGED",r.Reasons);
        Assert.Null(r.ValidUntilUtc);
    }

    [Fact]
    public void Old_evidence_and_exact_expiry_boundary_are_not_current()
    {
        var f=Fixture(Now.AddDays(-30));
        var r=RacCompetencyCertification.Evaluate(Plan,Policy,f.Criteria,f.Evidence,f.Reviews,TimeSpan.FromDays(30),Now);
        Assert.Equal("RETRAINING_REQUIRED",r.Status);
        Assert.Contains("ASSESSMENT_EXPIRED",r.Reasons);
        Assert.False(r.CertificationAuthorized);
    }

    [Fact]
    public void Missing_or_self_reviewed_artifact_cannot_qualify()
    {
        var f=Fixture();
        f.Reviews[0]=f.Reviews[0] with{ReviewerId=Plan.MemberId};
        f.Reviews[1]=f.Reviews[1] with{EvidenceSha256=new string('9',64)};
        var r=RacCompetencyCertification.Evaluate(Plan,Policy,f.Criteria,f.Evidence,f.Reviews[..^1],TimeSpan.FromDays(30),Now);
        Assert.Contains("SELF_REVIEW",r.Reasons);
        Assert.Contains("REVIEW_BINDING_MISMATCH",r.Reasons);
        Assert.Contains("MISSING_REVIEW",r.Reasons);
        Assert.False(r.CertificationAuthorized);
    }

    [Fact]
    public void Criteria_must_precede_observation_and_review_must_follow()
    {
        var f=Fixture();
        f.Criteria[0]=f.Criteria[0] with{DefinedUtc=Now};
        f.Reviews[1]=f.Reviews[1] with{ReviewedUtc=Now.AddDays(-3)};
        var r=RacCompetencyCertification.Evaluate(Plan,Policy,f.Criteria,f.Evidence,f.Reviews,TimeSpan.FromDays(30),Now);
        Assert.Contains("CRITERION_NOT_PREDECLARED",r.Reasons);
        Assert.Contains("INVALID_REVIEW_TIME",r.Reasons);
        Assert.NotEqual("DECLARED_CERTIFICATION_REVIEW_READY",r.Status);
    }

    [Fact]
    public void Declared_revocation_blocks_review_readiness()
    {
        var f=Fixture();
        var r=RacCompetencyCertification.Evaluate(Plan,Policy,f.Criteria,f.Evidence,f.Reviews,TimeSpan.FromDays(30),Now,revoked:true);
        Assert.Equal("RETRAINING_REQUIRED",r.Status);
        Assert.Contains("ASSESSMENT_REVOKED_DECLARED",r.Reasons);
        Assert.Null(r.ValidUntilUtc);
        Assert.False(r.ActivationAuthorized);
    }

    [Fact]
    public void Canonical_digest_is_independent_of_input_order_and_preserves_rejection()
    {
        var f=Fixture();
        var a=RacCompetencyCertification.Evaluate(Plan,Policy,f.Criteria,f.Evidence,f.Reviews,TimeSpan.FromDays(30),Now);
        var b=RacCompetencyCertification.Evaluate(Plan,Policy,f.Criteria.Reverse().ToArray(),f.Evidence.Reverse().ToArray(),
            f.Reviews.Reverse().ToArray(),TimeSpan.FromDays(30),Now);
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        f.Reviews[0]=f.Reviews[0] with{Approved=false};
        var c=RacCompetencyCertification.Evaluate(Plan,Policy,f.Criteria,f.Evidence,f.Reviews,TimeSpan.FromDays(30),Now);
        Assert.Contains("REVIEW_REJECTED",c.Reasons);
        Assert.NotEqual(a.EvidenceSha256,c.EvidenceSha256);
        Assert.False(c.CertificationAuthorized);
    }
}
