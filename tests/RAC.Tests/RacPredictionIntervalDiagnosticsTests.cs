using RAC.Application;

namespace RAC.Tests;

public sealed class RacPredictionIntervalDiagnosticsTests
{
    private static RacPredictionIntervalDiagnostics.Policy Policy() =>
        new("synthetic-interval-exercise", "SYNTHETIC_METHOD_ONLY", 30, 0.9m,
            -2m, 2m, 0.05m, 0.1m, 2m);
    private static RacPredictionIntervalDiagnostics.Observation[] Rows() =>
        Enumerable.Range(0, 60).Select(i =>
            new RacPredictionIntervalDiagnostics.Observation(i, 0m, 2m, 1m)).ToArray();
    private static RacPredictionIntervalDiagnostics.Assessment Evaluate(
        RacPredictionIntervalDiagnostics.Policy? policy = null,
        RacPredictionIntervalDiagnostics.Observation[]? rows = null) =>
        RacPredictionIntervalDiagnostics.Evaluate(policy ?? Policy(), rows ?? Rows());

    [Fact]
    public void Narrower_covered_interval_beats_fixed_baseline_in_both_windows()
    {
        var r = Evaluate();
        Assert.Equal("SYNTHETIC_DIAGNOSTIC_ONLY", r.Status);
        Assert.False(r.Abstain);
        Assert.Equal(30, r.Reference!.Samples);
        Assert.Equal(30, r.Holdout!.Samples);
        Assert.Equal(1m, r.Reference.EmpiricalCoverage);
        Assert.Equal(1m, r.Holdout.EmpiricalCoverage);
        Assert.Equal(2m, r.Holdout.MeanIntervalWidth);
        Assert.Equal(2m, r.Holdout.MeanIntervalScore);
        Assert.Equal(4m, r.Holdout.BaselineMeanIntervalScore);
        Assert.Equal(0m, r.CoverageDrop);
        Assert.Equal(0m, r.ScoreIncrease);
        Assert.False(r.ForecastAuthorized);
        Assert.False(r.ConfidenceCoverageVerified);
        Assert.False(r.ModelPromotionAuthorized);
        Assert.False(r.TradingAuthorized);
    }

    [Fact]
    public void Coverage_is_inclusive_and_interval_score_penalizes_under_and_over_misses()
    {
        var rows = Rows();
        rows[30] = rows[30] with { Actual = 0m };
        rows[31] = rows[31] with { Actual = 2m };
        rows[32] = rows[32] with { Actual = -1m };
        rows[33] = rows[33] with { Actual = 3m };
        var r = Evaluate(rows: rows);
        Assert.Equal(28m / 30m, r.Holdout!.EmpiricalCoverage);
        Assert.Equal(100m / 30m, r.Holdout.MeanIntervalScore);
        Assert.Equal(140m / 30m, r.Holdout.BaselineMeanIntervalScore);
        Assert.Equal(1, r.Holdout.BelowCount);
        Assert.Equal(1, r.Holdout.AboveCount);
    }

    [Fact]
    public void Wide_intervals_cannot_win_by_covering_every_case()
    {
        var rows = Rows().Select(x => x with { Lower = -100m, Upper = 100m }).ToArray();
        var r = Evaluate(rows: rows);
        Assert.Equal(1m, r.Holdout!.EmpiricalCoverage);
        Assert.Equal(200m, r.Holdout.MeanIntervalScore);
        Assert.True(r.Abstain);
        Assert.Contains("REFERENCE_BASELINE_NOT_BEATEN", r.Reasons);
        Assert.Contains("HOLDOUT_BASELINE_NOT_BEATEN", r.Reasons);
    }

    [Fact]
    public void Coverage_and_score_deterioration_are_visible_even_when_baseline_worse()
    {
        var p = Policy() with { BaselineLower = -100m, BaselineUpper = 100m };
        var rows = Rows();
        for (int i = 30; i < 36; i++)
            rows[i] = rows[i] with { Actual = -1m };
        var r = Evaluate(p, rows);
        Assert.Equal(0.8m, r.Holdout!.EmpiricalCoverage);
        Assert.Equal(0.2m, r.CoverageDrop);
        Assert.Equal(4m, r.ScoreIncrease);
        Assert.Contains("HOLDOUT_COVERAGE_SHORTFALL", r.Reasons);
        Assert.Contains("COVERAGE_DETERIORATION", r.Reasons);
        Assert.Contains("SCORE_DETERIORATION", r.Reasons);
        Assert.True(r.Abstain);
        Assert.False(r.ModelPromotionAuthorized);
    }

    [Fact]
    public void Weak_reference_is_not_hidden_by_strong_holdout()
    {
        var rows = Rows();
        for (int i = 0; i < 6; i++)
            rows[i] = rows[i] with { Actual = -1m };
        var r = Evaluate(Policy() with { BaselineLower = -100m, BaselineUpper = 100m }, rows);
        Assert.Contains("REFERENCE_COVERAGE_SHORTFALL", r.Reasons);
        Assert.True(r.Abstain);
        Assert.Equal(1m, r.Holdout!.EmpiricalCoverage);
        Assert.True(r.CoverageDrop < 0m);
        Assert.True(r.ScoreIncrease < 0m);
    }

    [Fact]
    public void Missing_or_duplicate_case_suppresses_both_window_metrics()
    {
        var rows = Rows();
        var missing = Evaluate(rows: rows.Skip(1).ToArray());
        Assert.Contains("MISSING_CASE", missing.Reasons);
        Assert.Null(missing.Reference);
        Assert.Null(missing.Holdout);
        var duplicated = Evaluate(rows: rows.Skip(1).Append(rows[1]).ToArray());
        Assert.Contains("DUPLICATE_CASE", duplicated.Reasons);
        Assert.Contains("MISSING_CASE", duplicated.Reasons);
        Assert.Null(duplicated.Reference);
        Assert.True(duplicated.Abstain);
        var conflicting = Evaluate(rows: rows.Append(rows[0] with { Actual = -1m }).ToArray());
        Assert.Contains("DUPLICATE_CASE", conflicting.Reasons);
        Assert.Null(conflicting.Holdout);
    }

    [Fact]
    public void Invalid_case_index_interval_or_amplitude_never_scores()
    {
        var rows = Rows();
        rows[0] = rows[0] with { Index = -1 };
        rows[1] = rows[1] with { Lower = 3m, Upper = 2m };
        rows[2] = rows[2] with { Actual = decimal.MaxValue };
        var r = Evaluate(rows: rows);
        Assert.Contains("CASE_INDEX_OUTSIDE_PROTOCOL", r.Reasons);
        Assert.Contains("INVALID_INTERVAL_OR_VALUE", r.Reasons);
        Assert.Null(r.Reference);
        Assert.True(r.Abstain);
    }

    [Fact]
    public void Rejects_non_synthetic_mode_and_unreasonable_protocol_dimensions()
    {
        var p = Policy();
        foreach (var invalid in new[]
        {
            p with { Mode = "LIVE" },
            p with { SamplesPerWindow = 29 },
            p with { SamplesPerWindow = 1001 },
            p with { NominalCoverage = 1m },
            p with { BaselineLower = 3m, BaselineUpper = 2m },
            p with { MaximumCoverageShortfall = -0.1m },
            p with { MaximumCoverageDrop = 1.1m },
            p with { MaximumScoreIncrease = -1m },
            p with { ScenarioId = "invalid|id" }
        })
        {
            var r = Evaluate(invalid);
            Assert.Contains("INVALID_SYNTHETIC_PROTOCOL", r.Reasons);
            Assert.Null(r.Reference);
            Assert.True(r.Abstain);
        }
    }

    [Fact]
    public void A_point_interval_and_equal_baseline_do_not_establish_superiority()
    {
        var rows = Rows().Select(x => x with { Lower = 1m, Upper = 1m }).ToArray();
        var r = Evaluate(Policy() with { BaselineLower = 1m, BaselineUpper = 1m }, rows);
        Assert.Equal(0m, r.Reference!.MeanIntervalScore);
        Assert.Equal(0m, r.Holdout!.BaselineMeanIntervalScore);
        Assert.Contains("REFERENCE_BASELINE_NOT_BEATEN", r.Reasons);
        Assert.Contains("HOLDOUT_BASELINE_NOT_BEATEN", r.Reasons);
        Assert.True(r.Abstain);
    }

    [Fact]
    public void Canonical_digest_binds_policy_and_values_and_is_order_independent()
    {
        var p = Policy();
        var rows = Rows();
        var a = Evaluate(p, rows);
        Assert.NotNull(a.EvidenceSha256);
        Assert.Equal(a.EvidenceSha256, Evaluate(p, rows.Reverse().ToArray()).EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256, Evaluate(p with { NominalCoverage = 0.8m }, rows).EvidenceSha256);
        rows[0] = rows[0] with { Actual = 0.5m };
        Assert.NotEqual(a.EvidenceSha256, Evaluate(p, rows).EvidenceSha256);
    }
}
