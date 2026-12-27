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

        // The caller's declared count is not evidence. Freeze a bounded snapshot
        // exactly once before validation or scoring and reject structural drift.
        var rows = new List<Observation>();
        if (observations is not null)
        {
            if (count is < 0 or > ResearchAbstentionAudit.MaximumObservations)
                reasons.Add("INVALID_OBSERVATION_COUNT");
            else
            {
                try
                {
                    foreach (var row in observations)
                    {
                        if (rows.Count == count)
                        {
                            reasons.Add("INVALID_OBSERVATION_COUNT");
                            break;
                        }
                        rows.Add(row);
                    }
                    if (rows.Count != count || observations.Count != count)
                    {
                        if (!reasons.Contains("INVALID_OBSERVATION_COUNT"))
                            reasons.Add("INVALID_OBSERVATION_COUNT");
                    }
                }
                catch (InvalidOperationException)
                {
                    if (!reasons.Contains("INVALID_OBSERVATION_COUNT"))
                        reasons.Add("INVALID_OBSERVATION_COUNT");
                }
            }

            if (reasons.Contains("INVALID_OBSERVATION_COUNT"))
                return new("RESEARCH_BLOCKED", reasons.ToArray(), 0,
                    null, null, null, false, false);

            if (rows.Any(x => x is null))
                reasons.Add("INVALID_OBSERVATION_ROW");
            else
            {
                if (rows.Any(x => x.Probability is < 0m or > 1m))
                    reasons.Add("INVALID_FORECAST_PROBABILITY");
                if (rows.Any(x => x.ForecastIssuedUtc == default
                    || x.OutcomeObservedUtc == default || evaluatedUtc == default
                    || x.OutcomeObservedUtc <= x.ForecastIssuedUtc
                    || x.OutcomeObservedUtc > evaluatedUtc))
                    reasons.Add("INVALID_OR_UNOBSERVED_OUTCOME_TIME");
                if (rows.Any(x => !x.OutOfSample))
                    reasons.Add("IN_SAMPLE_OBSERVATION");
                if (rows.Any(x => !x.SourceVerified))
                    reasons.Add("UNVERIFIED_OUTCOME_SOURCE");
                if (rows.Count > 0 &&
                    (rows.All(x => x.OutcomeOccurred) ||
                     rows.All(x => !x.OutcomeOccurred)))
                    reasons.Add("SINGLE_OUTCOME_CLASS");
            }
        }

        if (reasons.Count > 0)
            return new("RESEARCH_BLOCKED", reasons.ToArray(), count,
                null, null, null, false, false);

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
