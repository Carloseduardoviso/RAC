namespace RAC.Application;

// Bounded assessment of declared evidence recency. The 90-day horizon is
// a diagnostic review window only, not a certificate validity period.
public static class RacUniversityRetrainingReview
{
    public const int ReviewHorizonDays=90;
    private const int MaxObservationsPerModule=100;
    public sealed record Module(string ModuleId,int RecentPassedCount,int RecentFailedCount,
        int StalePassedCount,int StaleFailedCount,int ReusedDigestObservationCount,string Status);
    public sealed record Report(string Status,bool KnownSyntheticArtifactDeclared,IReadOnlyList<Module> Modules)
    {
        public bool PracticeVerified=>false;
        public bool IndependentReviewVerified=>false;
        public bool CertificationAuthorized=>false;
        public bool CareerAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Evaluate(RacOrganizationTrainingPolicy.Plan plan,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> observations,DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(observations);
        var expected=RacOrganizationTrainingPolicy.Create(plan.MemberId,plan.Role);
        if(now==default||plan.RequiredModules is null||expected.PlanId!=plan.PlanId||
            expected.Status!=plan.Status||!expected.RequiredModules.SequenceEqual(plan.RequiredModules,StringComparer.Ordinal)||
            observations.Count>MaxObservationsPerModule*expected.RequiredModules.Count)
            throw new ArgumentException("Invalid retraining scope.");
        if(observations.Any(o=>o is null||o.PlanId!=expected.PlanId||
            !expected.RequiredModules.Contains(o.ModuleId,StringComparer.Ordinal)||
            o.EvidenceSha256 is not {Length:64}||!o.EvidenceSha256.All(Uri.IsHexDigit)||
            o.ObservedUtc==default||o.ObservedUtc>now)||
            observations.GroupBy(x=>x.ModuleId,StringComparer.Ordinal).Any(g=>g.Count()>MaxObservationsPerModule))
            throw new ArgumentException("Invalid retraining declaration snapshot.");
        if(expected.RequiredModules.Count==0)
            return new("EXECUTOR_HOMOLOGATION_REQUIRED",false,Array.Empty<Module>());

        // Do not let repeated digests act as distinct evidence. Count all
        // observations sharing a digest even when their module or sign differs.
        var reused=observations.GroupBy(x=>x.EvidenceSha256,StringComparer.OrdinalIgnoreCase)
            .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var horizon=TimeSpan.FromDays(ReviewHorizonDays);
        var modules=expected.RequiredModules.Select(module=>
        {
            var rows=observations.Where(x=>x.ModuleId==module).ToArray();
            var recent=rows.Where(x=>now-x.ObservedUtc<horizon).ToArray();
            var stale=rows.Where(x=>now-x.ObservedUtc>=horizon).ToArray();
            var reusedCount=rows.Count(x=>reused.Contains(x.EvidenceSha256));
            // A later affirmative declaration cannot silently supersede a
            // negative. All declarations remain unverified and advisory.
            var status=rows.Length==0?"NO_DECLARATIONS":
                rows.Any(x=>!x.Passed)||reusedCount>0?"REVIEW_AND_RETRAINING_RECOMMENDED":
                recent.Length==0?"STALE_DECLARATIONS":"RECENT_DECLARATIONS_UNVERIFIED";
            return new Module(module,recent.Count(x=>x.Passed),recent.Count(x=>!x.Passed),
                stale.Count(x=>x.Passed),stale.Count(x=>!x.Passed),reusedCount,status);
        }).ToArray();
        // Existing catalog guard identifies only exact known aggregate artifacts.
        // Unknown or transformed artifacts still never become verified practice.
        var synthetic=observations.Count>0&&RacCompetencyTrainingReview.ContainsKnownSimulationArtifact(expected,observations);
        var reportStatus=observations.Count==0?"NO_DECLARATIONS":
            synthetic||modules.Any(x=>x.Status!="RECENT_DECLARATIONS_UNVERIFIED")?"REVIEW_AND_RETRAINING_RECOMMENDED":
            "RECENT_DECLARATIONS_UNVERIFIED";
        return new(reportStatus,synthetic,Array.AsReadOnly(modules));
    }
}
