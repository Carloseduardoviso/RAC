namespace RAC.Application;

/// <summary>Research-only abstention policy; never authorizes execution.</summary>
public static class ResearchDecisionAbstention
{
    public sealed record Result(bool Abstain, string[] Reasons, bool TradingAuthorized);

    public static Result Evaluate(
        IReadOnlyList<ResearchForecastCalibration.Observation>? observations,
        decimal baselineProbability, DateTimeOffset now,
        bool independentEvidenceVerified, bool independentRiskReviewApproved)
    {
        var calibration = ResearchForecastCalibration.Evaluate(observations, baselineProbability, now);
        var reasons = new List<string>(calibration.Reasons);
        if (!calibration.ResearchReviewEligible)
            reasons.Add("CALIBRATION_NOT_ELIGIBLE");
        if (!independentEvidenceVerified)
            reasons.Add("INDEPENDENT_EVIDENCE_REQUIRED");
        if (!independentRiskReviewApproved)
            reasons.Add("INDEPENDENT_RISK_REVIEW_REQUIRED");
        return new(reasons.Count != 0, reasons.ToArray(), false);
    }
}
