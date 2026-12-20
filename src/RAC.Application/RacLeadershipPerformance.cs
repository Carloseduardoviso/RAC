namespace RAC.Application;

/// <summary>Evaluates declared evidence for a period; does not authenticate or execute decisions.</summary>
public static class RacLeadershipPerformance
{
    public sealed record Observation(string MemberId, string EvidenceId, DateOnly Start, DateOnly End,
        int Competence, int Risk, int ReviewedDeliveries, int AcceptedDeliveries,
        decimal ActualComputeCost, decimal ComputeBudget, decimal? RiskAdjustedResult, bool Compliant);
    public sealed record Assessment(string MemberId, string EvidenceId, DateOnly Start, DateOnly End,
        int Quality, int CostEfficiency, decimal? RiskAdjustedResult, string Recommendation,
        bool RequiresIndependentReview, bool TradingAuthorized);

    public static Assessment Evaluate(Observation observation, DateOnly asOf, bool essential)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentException.ThrowIfNullOrWhiteSpace(observation.MemberId);
        ArgumentException.ThrowIfNullOrWhiteSpace(observation.EvidenceId);
        if (observation.EvidenceId != observation.EvidenceId.Trim() || observation.MemberId != observation.MemberId.Trim() ||
            observation.EvidenceId.Length > 128 || observation.EvidenceId.Any(char.IsControl) ||
            observation.MemberId.Length > 80 || observation.MemberId.Any(char.IsControl) ||
            observation.Start > observation.End || observation.End > asOf ||
            observation.ReviewedDeliveries <= 0 || observation.AcceptedDeliveries < 0 ||
            observation.AcceptedDeliveries > observation.ReviewedDeliveries ||
            observation.ActualComputeCost < 0 || observation.ComputeBudget <= 0)
            throw new ArgumentException("Invalid performance evidence.", nameof(observation));

        var quality = (int)(100m * observation.AcceptedDeliveries / observation.ReviewedDeliveries);
        var efficiency = observation.ActualComputeCost <= observation.ComputeBudget
            ? 100 : (int)(observation.ComputeBudget / observation.ActualComputeCost * 100m);
        var recommendation = RacLeadershipPolicy.Evaluate(observation.MemberId, essential,
            new(observation.Competence, quality, observation.Risk, efficiency, observation.Compliant));
        if (recommendation == "PROMOTION_REVIEW" && observation.RiskAdjustedResult is not > 0)
            recommendation = "INSUFFICIENT_RESULT_EVIDENCE";
        return new(observation.MemberId, observation.EvidenceId, observation.Start, observation.End,
            quality, efficiency, observation.RiskAdjustedResult, recommendation, true, false);
    }
}
