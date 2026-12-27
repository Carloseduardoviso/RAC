namespace RAC.Application;

/// <summary>
/// Etapa 08.08: only a research-review screen. No historical result can
/// authorize trading or prove independent prospective validation.
/// </summary>
public static class RacResearchPromotionGate
{
    public sealed record Decision(string Status, string[] Reasons,
        bool ResearchReviewEligible, bool TradingAuthorized);

    public static Decision Evaluate(RacShadowSixMonthValidation.Result? historical,
        IndependentResearchWindow? prospectiveWindow,
        DateTimeOffset reviewedUtc, bool prospectiveEvidenceVerified,
        bool independentHumanReviewApproved,
        IReadOnlyList<ResearchForecastCalibration.Observation>? forecastEvidence = null,
        decimal? predeclaredBaseline = null,
        bool independentForecastEvidenceVerified = false,
        bool independentRiskReviewApproved = false)
    {
        var reasons = new List<string>();
        if (historical is null || !historical.Available ||
            historical.Mode != "SIX_MONTH_WALK_FORWARD_RISK_SHADOW_ONLY")
            reasons.Add("HISTORICAL_STUDY_UNAVAILABLE");
        else
        {
            if (historical.PaperModified || historical.OrderPlacementEnabled ||
                historical.PromotionAllowed)
                reasons.Add("UNSAFE_HISTORICAL_FLAGS");
            // The historical loader derives its summary from the bounded per-agent
            // rows. Do not let a contradictory summary suppress the existing veto.
            var rows = historical.Rows;
            var bounded = rows is not null && rows.Count > 0 &&
                rows.Count <= RAC.Domain.RacMarketSymbols.Supported.Length;
            long unresolved = 0;
            int affectedAgents = 0, eligibleAgents = 0;
            bool malformed = !bounded;
            if (bounded)
            {
                foreach (var row in rows!)
                {
                    if (row is null || row.UnresolvedExits < 0)
                    {
                        malformed = true;
                        continue;
                    }
                    unresolved += row.UnresolvedExits;
                    if (row.UnresolvedExits > 0) affectedAgents++;
                    if (row.EligibleForResearchReview) eligibleAgents++;
                }
            }
            if (historical.UnresolvedExits > 0 || unresolved > 0)
                reasons.Add("UNRESOLVED_EXITS");
            if (historical.AgentsEligibleForResearchReview <= 0 || eligibleAgents == 0)
                reasons.Add("NO_RESEARCH_CANDIDATE");
            if (malformed || rows!.Count != historical.Agents ||
                historical.UnresolvedExits != unresolved ||
                historical.AgentsWithUnresolvedExits != affectedAgents ||
                historical.AgentsEligibleForResearchReview != eligibleAgents)
                reasons.Add("HISTORICAL_DATA_INCONSISTENT");
        }
        if (prospectiveWindow is null ||
            (prospectiveWindow != IndependentResearchWindow.V1 && prospectiveWindow != IndependentResearchWindow.V2))
            reasons.Add("PROSPECTIVE_WINDOW_UNKNOWN");
        else if (!prospectiveWindow.IsComplete(reviewedUtc))
            reasons.Add("PROSPECTIVE_WINDOW_INCOMPLETE");
        if (!prospectiveEvidenceVerified)
            reasons.Add("PROSPECTIVE_EVIDENCE_NOT_VERIFIED");
        if (!independentHumanReviewApproved)
            reasons.Add("INDEPENDENT_REVIEW_MISSING");

        // A historical review alone cannot override the forecast abstention policy.
        // Missing baseline is invalid, rather than silently choosing one after the fact.
        var abstention = ResearchDecisionAbstention.Evaluate(forecastEvidence,
            predeclaredBaseline ?? -1m, reviewedUtc,
            independentForecastEvidenceVerified, independentRiskReviewApproved);
        reasons.AddRange(abstention.Reasons);

        // This does not change PAPER, Testnet, or production guards.
        bool reviewEligible = reasons.Count == 0;
        return new Decision(reviewEligible ? "RESEARCH_REVIEW_ONLY" :
            "RESEARCH_BLOCKED", reasons.ToArray(), reviewEligible, false);
    }
}
