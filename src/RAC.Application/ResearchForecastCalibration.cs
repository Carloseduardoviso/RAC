namespace RAC.Application;

/// <summary>
/// Read-only binary-forecast calibration audit for independently held-out research.
/// The baseline must be fixed before inspecting the held-out outcomes. Labels that
/// claim out-of-sample status are not independent proof of a valid split.
/// No result can authorize orders, PAPER promotion or Testnet/REAL activation.
/// </summary>
public static class ResearchForecastCalibration
{
    public sealed record Observation(
        DateTimeOffset ForecastIssuedUtc,
        DateTimeOffset OutcomeObservedUtc,
        decimal Probability,
        bool OutcomeOccurred,
        bool OutOfSample,
        bool SourceVerified);

    public sealed record Assessment(
        string Status,
        string[] Reasons,
        int Samples,
        decimal? BrierScore,
        decimal? BaselineBrierScore,
        decimal? ExpectedCalibrationError,
        bool ResearchReviewEligible,
        bool TradingAuthorized);

    public const int MinimumSampleSize = 30;
    public const decimal MaximumExpectedCalibrationError = 0.15m;

    public static Assessment Evaluate(
        IReadOnlyList<Observation>? observations,
        decimal baselineProbability,
        DateTimeOffset evaluatedUtc)
    {
        var reasons = new List<string>();
        var count = observations?.Count ?? 0;

        if (count < MinimumSampleSize)
            reasons.Add("INSUFFICIENT_OUT_OF_SAMPLE_OBSERVATIONS");
        if (baselineProbability is < 0m or > 1m)
            reasons.Add("INVALID_PREDECLARED_BASELINE");

        if (observations is not null)
        {
            if (observations.Any(x => x.Probability is < 0m or > 1m))
                reasons.Add("INVALID_FORECAST_PROBABILITY");
            if (observations.Any(x => x.OutcomeObservedUtc <= x.ForecastIssuedUtc
                || x.OutcomeObservedUtc > evaluatedUtc))
                reasons.Add("INVALID_OR_UNOBSERVED_OUTCOME_TIME");
            if (observations.Any(x => !x.OutOfSample))
                reasons.Add("IN_SAMPLE_OBSERVATION");
            if (observations.Any(x => !x.SourceVerified))
                reasons.Add("UNVERIFIED_OUTCOME_SOURCE");
            if (observations.Count > 0 &&
                (observations.All(x => x.OutcomeOccurred) ||
                 observations.All(x => !x.OutcomeOccurred)))
                reasons.Add("SINGLE_OUTCOME_CLASS");
        }

        if (reasons.Count > 0)
            return new("RESEARCH_BLOCKED", reasons.ToArray(), count,
                null, null, null, false, false);

        var rows = observations!;
        decimal brier = rows.Average(x =>
        {
            decimal actual = x.OutcomeOccurred ? 1m : 0m;
            return (x.Probability - actual) * (x.Probability - actual);
        });
        decimal baselineBrier = rows.Average(x =>
        {
            decimal actual = x.OutcomeOccurred ? 1m : 0m;
            return (baselineProbability - actual) * (baselineProbability - actual);
        });

        // Fixed five equal-width bins; this diagnostic is sample-sensitive.
        decimal calibrationError = 0m;
        foreach (var bin in rows.GroupBy(x => Math.Min(4, (int)(x.Probability * 5m))))
        {
            decimal predicted = bin.Average(x => x.Probability);
            decimal observed = bin.Average(x => x.OutcomeOccurred ? 1m : 0m);
            calibrationError += Math.Abs(predicted - observed) * bin.Count() / rows.Count;
        }

        if (brier >= baselineBrier)
            reasons.Add("NO_IMPROVEMENT_OVER_BASELINE");
        if (calibrationError > MaximumExpectedCalibrationError)
            reasons.Add("CALIBRATION_ERROR_TOO_HIGH");

        bool eligible = reasons.Count == 0;
        return new(eligible ? "RESEARCH_REVIEW_ONLY" : "RESEARCH_BLOCKED",
            reasons.ToArray(), count, brier, baselineBrier, calibrationError,
            eligible, false);
    }
}
