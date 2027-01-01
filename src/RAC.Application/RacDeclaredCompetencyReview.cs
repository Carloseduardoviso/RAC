namespace RAC.Application;

/// <summary>
/// Composes one declared training snapshot with separately supplied review details.
/// Pure and unregistered: matching declaration fields does not verify provenance,
/// authenticate the reviewer, establish competence, or authorize any action.
/// </summary>
public static class RacDeclaredCompetencyReview
{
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
