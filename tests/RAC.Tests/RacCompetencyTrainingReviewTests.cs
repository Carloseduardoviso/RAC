using System.Security.Cryptography;
using System.Text;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacCompetencyTrainingReviewTests
{
    private static readonly DateTimeOffset Now=new(2026,12,23,13,0,0,TimeSpan.Zero);
    private static readonly string Policy=new('A',64);
    private static readonly RacOrganizationTrainingPolicy.Plan Plan=RacOrganizationTrainingPolicy.Create("daniel","MARKET_DISCOVERY");
    private static string Dig(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private sealed record Data(RacCompetencyCertification.Criterion[] Criteria,
        RacCompetencyCertification.PracticalEvidence[] Observations,RacCompetencyCertification.Review[] Reviews,
        RacCompetencyTrainingReview.Nomination[] Nominations,RacCompetencyTrainingReview.RegistryMember[] Roster);
    private static Data Create(RacOrganizationTrainingPolicy.Plan? plan=null,string reviewer="carlos")
    {
        plan??=Plan;
        var roster=RacOrganization.All.Select(x=>new RacCompetencyTrainingReview.RegistryMember(x.Id,x.Role,x.ReportsTo,"ACTIVE")).ToArray();
        var reviewerRole=roster.Single(x=>x.MemberId==reviewer).Role;
        var criteria=plan.RequiredModules.Select(m=>new RacCompetencyCertification.Criterion(m,Dig("criterion"+m),Now.AddDays(-3),16)).ToArray();
        var obs=criteria.Select(c=>new RacCompetencyCertification.PracticalEvidence(c.ModuleId,plan.PlanId,Policy,
            Dig("evidence"+c.ModuleId),c.CriterionSha256,Now.AddDays(-2),"TRAINING_ISOLATED",16,16)).ToArray();
        var reviews=obs.Select(e=>new RacCompetencyCertification.Review(e.ModuleId,plan.PlanId,Policy,reviewer,
            e.EvidenceSha256,e.CriterionSha256,Dig("review"+e.ModuleId),Now.AddDays(-1),true)).ToArray();
        var nominations=criteria.Select(c=>new RacCompetencyTrainingReview.Nomination(c.ModuleId,plan.PlanId,Policy,
            c.CriterionSha256,reviewer,reviewerRole,Now.AddDays(-3),Dig("nomination"+c.ModuleId))).ToArray();
        return new(criteria,obs,reviews,nominations,roster);
    }
    private static RacCompetencyTrainingReview.Report Evaluate(Data data,RacOrganizationTrainingPolicy.Plan? plan=null,
        string? policy=null,DateTimeOffset? at=null,bool revoked=false)=>RacCompetencyTrainingReview.Evaluate(plan??Plan,
            policy??Policy,data.Roster,data.Criteria,data.Observations,data.Reviews,data.Nominations,TimeSpan.FromDays(30),at??Now,revoked);

    [Fact]
    public void Current_declared_evidence_with_catalog_floor_and_review_assignment_is_never_certified()
    {
        var r=Evaluate(Create());
        Assert.Equal("DECLARED_COMPETENCY_REVIEW_READY",r.Status);
        Assert.All(r.Modules,m=>{Assert.True(m.MinimumCatalogCases>0);Assert.Empty(m.Reasons);});
        Assert.False(r.PracticeVerified);Assert.False(r.IndependentReviewVerified);Assert.False(r.CertificationAuthorized);
        Assert.False(r.CareerAuthorized);Assert.False(r.ActivationAuthorized);Assert.False(r.TradingAuthorized);
    }
    [Fact]
    public void Policy_lab_hash_cannot_masquerade_as_practical_evidence()
    {
        var data=Create();var simulation=RacOrganizationTrainingExerciseV2.Run(Plan);
        data.Observations[0]=data.Observations[0] with{EvidenceSha256=simulation.EvidenceSha256};
        data.Reviews[0]=data.Reviews[0] with{EvidenceSha256=simulation.EvidenceSha256};
        var r=Evaluate(data);
        Assert.NotEqual("DECLARED_COMPETENCY_REVIEW_READY",r.Status);
        Assert.Contains("KNOWN_SIMULATION_ARTIFACT",r.Modules[0].Reasons);
    }
    [Fact]
    public void Criteria_cannot_reduce_catalog_floor()
    {
        var data=Create();
        data.Criteria[0]=data.Criteria[0] with{MinimumChecks=1};
        var r=Evaluate(data);
        Assert.Contains("CRITERION_BELOW_CATALOG_FLOOR",r.Modules[0].Reasons);
        Assert.False(r.CertificationAuthorized);
    }
    [Fact]
    public void Reviewer_must_be_declared_active_exact_and_preassigned()
    {
        var f=Create();
        var i=Array.FindIndex(f.Roster,x=>x.MemberId=="carlos");
        f.Roster[i]=f.Roster[i] with{State="REGISTERED"};
        f.Nominations[1]=f.Nominations[1] with{ReviewerRole="RESEARCH"};
        f.Nominations[2]=f.Nominations[2] with{DefinedUtc=Now};
        var r=Evaluate(f);
        Assert.Contains("REVIEWER_NOT_ACTIVE",r.Modules[0].Reasons);
        Assert.Contains("REVIEWER_ROLE_MISMATCH",r.Modules[1].Reasons);
        Assert.Contains("REVIEW_ASSIGNMENT_NOT_PREDECLARED",r.Modules[2].Reasons);
        Assert.False(r.IndependentReviewVerified);
    }
    [Fact]
    public void Missing_or_foreign_assignment_fails_closed()
    {
        var f=Create();
        f.Nominations[0]=f.Nominations[0] with{PlanId=Dig("foreign")};
        var r=Evaluate(f with{Nominations=f.Nominations[..^1]});
        Assert.Contains("REVIEW_ASSIGNMENT_BINDING_MISMATCH",r.Modules[0].Reasons);
        Assert.Contains("MISSING_REVIEW_ASSIGNMENT",r.Modules[^1].Reasons);
    }
    [Fact]
    public void Self_or_subordinate_cannot_review_candidate()
    {
        var candidate=RacOrganizationTrainingPolicy.Create("rebeca","RESEARCH");
        var r=Evaluate(Create(candidate,"daniel"),candidate);
        Assert.All(r.Modules,x=>Assert.Contains("REVIEWER_CONFLICT",x.Reasons));
        var self=Evaluate(Create(Plan,"daniel"));
        Assert.All(self.Modules,x=>Assert.Contains("REVIEWER_CONFLICT",x.Reasons));
    }
    [Fact]
    public void Revocation_policy_change_and_expiry_require_retraining_without_permissions()
    {
        var f=Create();
        foreach(var r in new[]{Evaluate(f,revoked:true),Evaluate(f,policy:new string('B',64)),
            Evaluate(f,at:Now.AddDays(28))})
        {
            Assert.Equal("RETRAINING_REQUIRED",r.Status);
            Assert.False(r.CareerAuthorized);
            Assert.False(r.ActivationAuthorized);
        }
    }
    [Fact]
    public void Historical_v1_to_v5_capital_specialization_gap_is_preserved_and_v6_is_not_certification()
    {
        var plan=RacOrganizationTrainingPolicy.Create("rafael","CAPITAL_ANALYSIS");
        var historical = RacOrganizationTrainingExercise.Run(plan).Modules
            .Concat(RacOrganizationTrainingExerciseV2.Run(plan).Modules)
            .Concat(RacOrganizationTrainingExerciseV3.Run(plan).Modules)
            .Concat(RacOrganizationTrainingExerciseV4.Run(plan).Modules)
            .Concat(RacOrganizationTrainingExerciseV5.Run(plan).Modules)
            .Where(x=>x.ModuleId=="ADVISORY_ONLY_CAPACITY"||x.ModuleId=="LEDGER_RECONCILIATION").ToArray();
        Assert.Equal(10,historical.Length);
        Assert.All(historical,x=>{Assert.Empty(x.Cases);Assert.Equal("NOT_VERIFIED",x.Status);});
        var r=Evaluate(Create(plan),plan);
        Assert.All(r.Modules.Where(x=>x.ModuleId=="ADVISORY_ONLY_CAPACITY"||x.ModuleId=="LEDGER_RECONCILIATION"),x=>
        {
            Assert.Equal(4,x.MinimumCatalogCases);
            Assert.DoesNotContain("PRACTICAL_RUBRIC_NOT_COVERED",x.Reasons);
        });
        Assert.False(r.PracticeVerified);
        Assert.False(r.IndependentReviewVerified);
        Assert.False(r.CertificationAuthorized);
        Assert.False(r.ActivationAuthorized);
        Assert.False(r.TradingAuthorized);
    }
    [Fact]
    public void Duplicate_reviewer_assignment_is_invalid()
    {
        var f=Create();
        var r=Evaluate(f with{Nominations=f.Nominations.Append(f.Nominations[0]).ToArray()});
        Assert.Equal("INVALID_REVIEW_INPUT",r.Status);
        Assert.False(r.CareerAuthorized);
    }
}
