namespace RAC.Application;

/// <summary>
/// Composes one declared training snapshot with separately supplied review details.
/// Pure and unregistered: matching declaration fields does not verify provenance,
/// authenticate the reviewer, establish competence, or authorize any action.
/// </summary>
public static class RacDeclaredCompetencyReview
{
    // The current declaration and supplied historical diagnostic are distinct.
    // Neither matching the latest rows nor reviewing them verifies their origin.
    public sealed record HistoryReport(string Status,string CurrentReviewStatus,
        IReadOnlyList<RacCompetencyTrainingReview.ModuleGap> CurrentModules,
        RacUniversityRetrainingReview.Report HistoricalReview)
    {
        public bool HistoryVerified=>false;
        public bool PracticeVerified=>false;
        public bool IndependentReviewVerified=>false;
        public bool CertificationAuthorized=>false;
        public bool CareerAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static HistoryReport EvaluateWithHistory(
        RacOrganizationTrainingPolicy.Plan plan,string currentPolicySha256,
        IReadOnlyList<RacCompetencyTrainingReview.RegistryMember> roster,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> declarations,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> history,
        IReadOnlyList<RacCompetencyCertification.Criterion> criteria,
        IReadOnlyList<RacCompetencyCertification.PracticalEvidence> details,
        IReadOnlyList<RacCompetencyCertification.Review> reviews,
        IReadOnlyList<RacCompetencyTrainingReview.Nomination> nominations,
        TimeSpan validFor,DateTimeOffset now,bool revoked=false)
    {
        var current=Evaluate(plan,currentPolicySha256,roster,declarations,criteria,
            details,reviews,nominations,validFor,now,revoked);
        var historical=RacUniversityRetrainingReview.Evaluate(plan,history,now);

        // The current snapshot cannot omit a module present in the supplied
        // history, silently select an older row, or choose between equal times.
        var selected=declarations.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var groups=history.GroupBy(x=>x.ModuleId,StringComparer.Ordinal).ToArray();
        if(groups.Length!=selected.Count)
            throw new ArgumentException("Current declaration history scope differs.");
        foreach(var group in groups)
        {
            var latestTime=group.Max(x=>x.ObservedUtc);
            var latestRows=group.Where(x=>x.ObservedUtc==latestTime).ToArray();
            if(latestRows.Length!=1||!selected.TryGetValue(group.Key,out var declared)||
                declared.ObservedUtc!=latestRows[0].ObservedUtc||declared.PlanId!=latestRows[0].PlanId||
                declared.Passed!=latestRows[0].Passed||
                !string.Equals(declared.EvidenceSha256,latestRows[0].EvidenceSha256,StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Current declaration is not the unique latest historical row.");
        }

        var status=current.Status=="DECLARED_COMPETENCY_REVIEW_READY"&&
            historical.Status=="RECENT_DECLARATIONS_UNVERIFIED"?"DECLARED_HISTORY_COMPETENCY_REVIEW_READY":
            current.Status=="RETRAINING_REQUIRED"||historical.Status=="REVIEW_AND_RETRAINING_RECOMMENDED"?
                "REVIEW_AND_RETRAINING_RECOMMENDED":"DECLARED_HISTORY_COMPETENCY_REVIEW_INCOMPLETE";
        return new(status,current.Status,current.Modules,historical);
    }

    public static RacCompetencyTrainingReview.Report Evaluate(
        RacOrganizationTrainingPolicy.Plan plan,string currentPolicySha256,
        IReadOnlyList<RacCompetencyTrainingReview.RegistryMember> roster,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> declarations,
        IReadOnlyList<RacCompetencyCertification.Criterion> criteria,
        IReadOnlyList<RacCompetencyCertification.PracticalEvidence> details,
        IReadOnlyList<RacCompetencyCertification.Review> reviews,
        IReadOnlyList<RacCompetencyTrainingReview.Nomination> nominations,
        TimeSpan validFor,DateTimeOffset now,bool revoked=false)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        ArgumentNullException.ThrowIfNull(details);
        if(now==default)
            throw new ArgumentException("Explicit declaration review time required.");
        var baseline=RacOrganizationTrainingPolicy.Assess(plan,declarations,now);
        if(baseline.Status is "INVALID_PLAN" or "INVALID_EVIDENCE")
            throw new ArgumentException("Invalid training declaration snapshot.");
        if(details.Count>plan.RequiredModules.Count||
            details.Any(x=>x is null||string.IsNullOrEmpty(x.ModuleId))||
            details.Select(x=>x.ModuleId).Distinct(StringComparer.Ordinal).Count()!=details.Count)
            throw new ArgumentException("Invalid detailed declaration snapshot.");

        // A missing detail stays missing. Reject an unrelated or conflicting
        // detail instead of silently dropping it or manufacturing details from
        // a Boolean observation. The existing evaluator validates the criteria,
        // policy version, checks, reviewer assignments and documentary status.
        var byModule=declarations.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        foreach(var item in details)
        {
            if(!byModule.TryGetValue(item.ModuleId,out var declared)||
                item.PlanId!=declared.PlanId||
                !string.Equals(item.EvidenceSha256,declared.EvidenceSha256,StringComparison.OrdinalIgnoreCase)||
                item.ObservedUtc!=declared.ObservedUtc||
                declared.Passed!=(item.PassedChecks==item.EvaluatedChecks))
                throw new ArgumentException("Detailed declaration identity differs.");
        }

        return RacCompetencyTrainingReview.Evaluate(plan,currentPolicySha256,roster,criteria,
            details,reviews,nominations,validFor,now,revoked);
    }
}
