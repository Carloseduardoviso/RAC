using RAC.Application;
using static RAC.Application.RacSyntheticUniversityCohortReview;

namespace RAC.Tests;

public sealed class RacSyntheticUniversityCohortReviewTests
{
    private static readonly DateTimeOffset Now = new(2026,12,30,12,0,0,TimeSpan.Zero);
    private static Member Make(string id,string role, int? days = null,bool passed = true)
    {
        var plan = RacOrganizationTrainingPolicy.Create(id,role);
        var observations = days.HasValue && plan.RequiredModules.Count > 0
            ? new[] { new RacOrganizationTrainingPolicy.Observation(plan.RequiredModules[0],new string('A',64),passed,
                Now.AddDays(-days.Value),plan.PlanId) }
            : Array.Empty<RacOrganizationTrainingPolicy.Observation>();
        return new(id,role,observations);
    }

    [Fact]
    public void Reconciles_shared_and_specialized_curricula_without_double_counting_members()
    {
        var first = Make("demo-a","MARKET_DISCOVERY",1);
        var second = Make("demo-b","CAPITAL_ANALYSIS");
        var result = Evaluate(Now,[first,second]);
        Assert.Equal(2,result.MemberCount);
        Assert.Equal(2,result.CurriculumMemberCount);
        Assert.Equal(12,result.TotalRequiredModuleAssignments);
        var shared = Assert.Single(result.Modules,x => x.ModuleId == "SECURITY_AND_SCOPE");
        Assert.Equal(2,shared.RequiredMembers);
        Assert.Equal(1,shared.NoDeclarations);
        Assert.Equal(1,shared.RecentUnverified);
        Assert.Equal(0,shared.StaleDeclarations);
        Assert.Equal(0,shared.ReviewRecommended);
        var specialized = Assert.Single(result.Modules,x => x.ModuleId == "ADVISORY_ONLY_CAPACITY");
        Assert.Equal(1,specialized.RequiredMembers);
        Assert.Equal(1,specialized.NoDeclarations);
        Assert.Equal(12,result.Modules.Sum(x => x.RequiredMembers));
        Assert.All(result.Modules,x => Assert.Equal(x.RequiredMembers,
            x.NoDeclarations+x.RecentUnverified+x.StaleDeclarations+x.ReviewRecommended));
        Assert.True(specialized.CatalogCoveredMembers > 0);
    }

    [Fact]
    public void Stale_and_negative_declarations_remain_distinct_and_never_certify()
    {
        var result = Evaluate(Now,[Make("demo-a","MARKET_DISCOVERY",90),
            Make("demo-b","CAPITAL_ANALYSIS",1,false)]);
        var shared = Assert.Single(result.Modules,x => x.ModuleId == "SECURITY_AND_SCOPE");
        Assert.Equal(1,shared.StaleDeclarations);
        Assert.Equal(1,shared.ReviewRecommended);
        Assert.False(result.PracticeVerified);
        Assert.False(result.CertificationAuthorized);
        Assert.False(result.IndependentReviewVerified);
        Assert.False(result.ActivationAuthorized);
    }

    [Fact]
    public void Unknown_curriculum_is_reported_separately_from_complete_coverage()
    {
        var result = Evaluate(Now,[Make("demo-a","UNDECLARED_ROLE"),Make("demo-b","CAPITAL_ANALYSIS")]);
        Assert.Equal(2,result.MemberCount);
        Assert.Equal(1,result.CurriculumMemberCount);
        Assert.Equal(1,result.UnknownCurriculumMembers);
        Assert.Equal(6,result.TotalRequiredModuleAssignments);
        Assert.Equal("CURRICULUM_SCOPE_INCOMPLETE",result.Status);
    }

    [Fact]
    public void Ordering_is_stable_for_reordered_cohort_members()
    {
        var members = new[]{Make("demo-b","CAPITAL_ANALYSIS"),Make("demo-a","MARKET_DISCOVERY",1)};
        var first = Evaluate(Now,members);
        var reversed = Evaluate(Now,members.Reverse().ToArray());
        Assert.Equal(first.Modules.ToArray(),reversed.Modules.ToArray());
        Assert.Equal(first.Status,reversed.Status);
        Assert.Equal(first.Modules.Select(x=>x.ModuleId).Order(StringComparer.Ordinal),first.Modules.Select(x=>x.ModuleId));
    }

    [Fact]
    public void Rejects_empty_or_oversized_cohort_duplicate_ids_and_mismatched_plan()
    {
        var sample=Make("demo-a","MARKET_DISCOVERY",1);
        Assert.Throws<ArgumentException>(()=>Evaluate(Now,[]));
        Assert.Throws<ArgumentException>(()=>Evaluate(Now,Enumerable.Repeat(sample,33).ToArray()));
        Assert.Throws<ArgumentException>(()=>Evaluate(Now,[sample,sample]));
        Assert.Throws<ArgumentException>(()=>Evaluate(Now,[sample with { MemberId="nonfixture" }]));
        Assert.Throws<ArgumentException>(()=>Evaluate(Now,[sample with { MemberId="demo-b" }]));
        Assert.Throws<ArgumentException>(()=>Evaluate(default,[sample]));
    }
}