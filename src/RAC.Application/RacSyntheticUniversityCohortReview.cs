namespace RAC.Application;

/// <summary>Advisory formation coverage over a bounded fictional cohort.</summary>
public static class RacSyntheticUniversityCohortReview
{
    public sealed record Member(string MemberId,string Role,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> Observations);
    public sealed record ModuleRow(string ModuleId,int RequiredMembers,int CatalogCoveredMembers,
        int NoDeclarations,int RecentUnverified,int StaleDeclarations,int ReviewRecommended);
    public sealed record Report(string Status,int MemberCount,int CurriculumMemberCount,
        int UnknownCurriculumMembers,int TotalRequiredModuleAssignments,IReadOnlyList<ModuleRow> Modules)
    {
        public string Scope => "SYNTHETIC_ONLY";
        public bool PracticeVerified => false;
        public bool IndependentReviewVerified => false;
        public bool CertificationAuthorized => false;
        public bool CareerAuthorized => false;
        public bool ActivationAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Report Evaluate(DateTimeOffset now,IReadOnlyList<Member> cohort)
    {
        ArgumentNullException.ThrowIfNull(cohort);
        if (now == default || cohort.Count is < 1 or > 32)
            throw new ArgumentException("Bounded fictional cohort required.");
        var members = cohort.ToArray();
        if (members.Length is < 1 or > 32 ||
            members.Any(x=>x is null || !IsFixtureId(x.MemberId) || x.Observations is null) ||
            members.Select(x=>x.MemberId).Distinct(StringComparer.Ordinal).Count()!=members.Length)
            throw new ArgumentException("Invalid fictional cohort members.");

        var assignments = new List<(RacCompetencyTrainingReview.ModuleCatalog Catalog,
            RacUniversityRetrainingReview.Module Review)>();
        var unknown = 0;
        var reviewRequired = false;
        foreach (var member in members)
        {
            var plan = RacOrganizationTrainingPolicy.Create(member.MemberId,member.Role);
            var review = RacUniversityRetrainingReview.Evaluate(plan,member.Observations,now);
            if (plan.RequiredModules.Count == 0)
            {
                unknown++;
                continue;
            }
            var catalog = RacCompetencyTrainingReview.DescribeCurriculum(plan);
            var byModule = review.Modules.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
            foreach (var item in catalog)
                assignments.Add((item,byModule[item.ModuleId]));
            reviewRequired |= review.Status!="RECENT_DECLARATIONS_UNVERIFIED" ||
                catalog.Any(x=>x.CatalogStatus!="RUBRIC_FLOOR_ONLY");
        }

        var modules = assignments.GroupBy(x=>x.Catalog.ModuleId,StringComparer.Ordinal)
            .OrderBy(g=>g.Key,StringComparer.Ordinal)
            .Select(g=>new ModuleRow(g.Key,g.Count(),
                g.Count(x=>x.Catalog.CatalogStatus=="RUBRIC_FLOOR_ONLY"),
                g.Count(x=>x.Review.Status=="NO_DECLARATIONS"),
                g.Count(x=>x.Review.Status=="RECENT_DECLARATIONS_UNVERIFIED"),
                g.Count(x=>x.Review.Status=="STALE_DECLARATIONS"),
                g.Count(x=>x.Review.Status=="REVIEW_AND_RETRAINING_RECOMMENDED"))).ToArray();

        var status = unknown>0?"CURRICULUM_SCOPE_INCOMPLETE":
            reviewRequired?"REVIEW_AND_RETRAINING_RECOMMENDED":"RECENT_DECLARATIONS_UNVERIFIED";
        return new(status,members.Length,members.Length-unknown,unknown,assignments.Count,
            Array.AsReadOnly(modules));
    }

    private static bool IsFixtureId(string? id) => id is {Length:>5 and <=80} &&
        id.StartsWith("demo-",StringComparison.Ordinal) &&
        id.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}