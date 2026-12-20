using RAC.Application;

namespace RAC.Tests;

public sealed class ResearchForecastCalibrationTests
{
    private static ResearchForecastCalibration.Observation[] ValidRows() =>
        Enumerable.Range(0, 40).Select(i =>
        {
            bool occurred = i % 2 == 0;
            var issued = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(i);
            return new ResearchForecastCalibration.Observation(
                issued, issued.AddDays(1), occurred ? 0.9m : 0.1m,
                occurred, true, true);
        }).ToArray();

    private static ResearchForecastCalibration.Assessment Check(
        IReadOnlyList<ResearchForecastCalibration.Observation>? rows,
        decimal baseline = 0.5m) =>
        ResearchForecastCalibration.Evaluate(rows, baseline,
            new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Strong_held_out_forecast_only_qualifies_for_human_research_review()
    {
        var result = Check(ValidRows());
        Assert.Equal("RESEARCH_REVIEW_ONLY", result.Status);
        Assert.True(result.ResearchReviewEligible);
        Assert.False(result.TradingAuthorized);
        Assert.Equal(40, result.Samples);
        Assert.Equal(0.01m, result.BrierScore);
        Assert.Equal(0.25m, result.BaselineBrierScore);
        Assert.Equal(0.1m, result.ExpectedCalibrationError);
        Assert.Empty(result.Reasons);
    }

    [Fact]
    public void Incomplete_or_single_class_samples_fail_closed()
    {
        Assert.Contains("INSUFFICIENT_OUT_OF_SAMPLE_OBSERVATIONS",
            Check(ValidRows().Take(29).ToArray()).Reasons);
        Assert.Contains("INSUFFICIENT_OUT_OF_SAMPLE_OBSERVATIONS", Check(null).Reasons);
        var onlyWins = ValidRows().Select(x => x with { OutcomeOccurred = true }).ToArray();
        Assert.Contains("SINGLE_OUTCOME_CLASS", Check(onlyWins).Reasons);
    }

    [Fact]
    public void Unverified_in_sample_or_future_outcomes_are_rejected()
    {
        var rows = ValidRows();
        rows[0] = rows[0] with { OutOfSample = false, SourceVerified = false };
        rows[1] = rows[1] with { OutcomeObservedUtc = rows[1].ForecastIssuedUtc };
        rows[2] = rows[2] with { OutcomeObservedUtc = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        var result = Check(rows);
        Assert.Contains("IN_SAMPLE_OBSERVATION", result.Reasons);
        Assert.Contains("UNVERIFIED_OUTCOME_SOURCE", result.Reasons);
        Assert.Contains("INVALID_OR_UNOBSERVED_OUTCOME_TIME", result.Reasons);
        Assert.Null(result.BrierScore);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Invalid_probabilities_and_baseline_cannot_score()
    {
        var rows = ValidRows();
        rows[0] = rows[0] with { Probability = 1.1m };
        var result = Check(rows, -0.1m);
        Assert.Contains("INVALID_FORECAST_PROBABILITY", result.Reasons);
        Assert.Contains("INVALID_PREDECLARED_BASELINE", result.Reasons);
        Assert.Null(result.ExpectedCalibrationError);
    }

    [Fact]
    public void Inferior_forecast_is_blocked_even_with_verified_sources()
    {
        var rows = ValidRows().Select(x => x with
        {
            Probability = x.OutcomeOccurred ? 0.1m : 0.9m
        }).ToArray();
        var result = Check(rows);
        Assert.Contains("NO_IMPROVEMENT_OVER_BASELINE", result.Reasons);
        Assert.Contains("CALIBRATION_ERROR_TOO_HIGH", result.Reasons);
        Assert.False(result.ResearchReviewEligible);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Constant_uninformative_forecast_fails_comparison()
    {
        var rows = ValidRows().Select(x => x with { Probability = 0.5m }).ToArray();
        var result = Check(rows);
        Assert.Contains("NO_IMPROVEMENT_OVER_BASELINE", result.Reasons);
        Assert.False(result.ResearchReviewEligible);
    }
}
