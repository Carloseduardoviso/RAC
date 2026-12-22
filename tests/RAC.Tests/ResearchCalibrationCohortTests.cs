using RAC.Application;

namespace RAC.Tests;

public sealed class ResearchCalibrationCohortTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Start.AddDays(45);
    private static readonly string Proof = new('A', 64);
    private static ResearchCalibrationCohort.Plan Plan() => new(
        "binary-research-task", "model-v1", Start.AddDays(-1), Start, Start.AddDays(41), 0.5m,
        Enumerable.Range(1, 40).Select(i =>
            new ResearchCalibrationCohort.Case($"event-{i:D2}", Start.AddDays(i))).ToArray());

    private static ResearchCalibrationCohort.Row[] Rows(ResearchCalibrationCohort.Plan plan) =>
        plan.Cases.Select((c, i) =>
        {
            bool actual = i % 2 == 0;
            return new ResearchCalibrationCohort.Row(c.EventId, plan.TaskId, plan.ModelVersion,
                c.TargetUtc.AddHours(-1), c.TargetUtc, c.TargetUtc.AddHours(2),
                actual ? 0.9m : 0.1m, actual, true, true, Proof, Proof);
        }).ToArray();

    private static ResearchCalibrationCohort.Result Evaluate(
        ResearchCalibrationCohort.Plan plan, ResearchCalibrationCohort.Row[] rows,
        string? manifest = null, DateTimeOffset? now = null) =>
        ResearchCalibrationCohort.Evaluate(plan, manifest ?? ResearchCalibrationCohort.Freeze(plan),
            rows, now ?? Now);

    [Fact]
    public void Complete_predeclared_cohort_reuses_calibration_but_never_authorizes()
    {
        var plan = Plan();
        var result = Evaluate(plan, Rows(plan));
        Assert.True(result.StructurallyComplete);
        Assert.NotNull(result.Calibration);
        Assert.Equal(40, result.Calibration!.Samples);
        Assert.Equal(0.01m, result.Calibration.BrierScore);
        Assert.Equal(0.25m, result.Calibration.BaselineBrierScore);
        Assert.True(result.Calibration.ResearchReviewEligible);
        Assert.False(result.IndependentEvidenceVerified);
        Assert.False(result.TradingAuthorized);
        Assert.Empty(result.Reasons);
    }

    [Fact]
    public void Repeated_or_conflicting_forecast_cannot_inflate_sample_size()
    {
        var plan = Plan();
        var rows = Rows(plan);
        foreach (var duplicate in new[] { rows[0], rows[0] with { Probability = 0.1m } })
        {
            var result = Evaluate(plan, rows.Append(duplicate).ToArray());
            Assert.False(result.StructurallyComplete);
            Assert.Null(result.Calibration);
            Assert.Contains("DUPLICATE_EVENT_ROW", result.Reasons);
        }
    }

    [Fact]
    public void Renaming_an_event_cannot_duplicate_the_same_target_in_a_task()
    {
        var plan = Plan();
        var cases = plan.Cases.Append(plan.Cases[0] with { EventId = "alias" }).ToArray();
        Assert.Throws<ArgumentException>(() => ResearchCalibrationCohort.Freeze(plan with { Cases = cases }));
    }

    [Fact]
    public void Missing_adverse_row_or_unregistered_row_blocks_metrics()
    {
        var plan = Plan();
        var rows = Rows(plan);
        var omitted = Evaluate(plan, rows.Where(x => x.OutcomeOccurred).ToArray());
        Assert.Contains("MISSING_EVENT_ROW", omitted.Reasons);
        Assert.Null(omitted.Calibration);
        var injected = Evaluate(plan, rows.Append(rows[0] with { EventId = "extra" }).ToArray());
        Assert.Contains("UNREGISTERED_EVENT_ROW", injected.Reasons);
        Assert.Null(injected.Calibration);
    }

    [Fact]
    public void Baseline_task_version_or_case_mutation_breaks_manifest()
    {
        var plan = Plan();
        var manifest = ResearchCalibrationCohort.Freeze(plan);
        foreach (var changed in new[]
        {
            plan with { BaselineProbability = 0.9m },
            plan with { TaskId = "other-task" },
            plan with { ModelVersion = "model-v2" },
            plan with { Cases = plan.Cases.Take(39).ToArray() }
        })
        {
            var result = Evaluate(changed, Rows(changed), manifest);
            Assert.Contains("MANIFEST_MISMATCH", result.Reasons);
            Assert.Null(result.Calibration);
        }
    }

    [Fact]
    public void Forecast_after_target_or_outcome_before_target_is_not_point_in_time()
    {
        var plan = Plan();
        var rows = Rows(plan);
        rows[0] = rows[0] with { ForecastPublishedUtc = rows[0].TargetUtc };
        rows[1] = rows[1] with { OutcomePublishedUtc = rows[1].TargetUtc.AddTicks(-1) };
        var result = Evaluate(plan, rows);
        Assert.Contains("INVALID_FORECAST_PUBLICATION", result.Reasons);
        Assert.Contains("INVALID_OUTCOME_PUBLICATION", result.Reasons);
        Assert.Null(result.Calibration);
    }

    [Fact]
    public void Not_yet_mature_or_unverified_source_cannot_score()
    {
        var plan = Plan();
        var rows = Rows(plan);
        rows[0] = rows[0] with { SourceVerified = false, ForecastArtifactSha256 = "invalid" };
        rows[1] = rows[1] with { OutOfSample = false };
        var result = Evaluate(plan, rows, now: Start.AddDays(5));
        Assert.Contains("HOLDOUT_NOT_COMPLETE", result.Reasons);
        Assert.Contains("INVALID_OUTCOME_PUBLICATION", result.Reasons);
        Assert.Contains("UNVERIFIED_OUTCOME_SOURCE", result.Reasons);
        Assert.Contains("INVALID_ARTIFACT_DIGEST", result.Reasons);
        Assert.Contains("IN_SAMPLE_OBSERVATION", result.Reasons);
        Assert.Null(result.Calibration);
    }

    [Fact]
    public void Rejects_freeze_during_holdout_and_time_or_task_mismatch()
    {
        var plan = Plan();
        Assert.Throws<ArgumentException>(() => ResearchCalibrationCohort.Freeze(plan with { FrozenUtc = Start }));
        var rows = Rows(plan);
        rows[0] = rows[0] with { TaskId = "different-task" };
        rows[1] = rows[1] with { TargetUtc = rows[1].TargetUtc.AddMinutes(1) };
        var result = Evaluate(plan, rows);
        Assert.Contains("EVENT_BINDING_MISMATCH", result.Reasons);
        Assert.Null(result.Calibration);
    }

    [Fact]
    public void Manifest_and_report_are_stable_under_input_order_and_utc_offset()
    {
        var plan = Plan();
        var rows = Rows(plan);
        var manifest = ResearchCalibrationCohort.Freeze(plan);
        var reordered = plan with
        {
            FrozenUtc = plan.FrozenUtc.ToOffset(TimeSpan.FromHours(-4)),
            Cases = plan.Cases.Reverse().Select(c => c with { TargetUtc = c.TargetUtc.ToOffset(TimeSpan.FromHours(-4)) }).ToArray()
        };
        Assert.Equal(manifest, ResearchCalibrationCohort.Freeze(reordered));
        var a = Evaluate(plan, rows);
        var b = Evaluate(reordered, rows.Reverse().ToArray(), manifest);
        Assert.Equal(a.EvidenceSha256, b.EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,
            Evaluate(plan, rows.Select((r, i) => i == 0 ? r with { Probability = 0.8m } : r).ToArray()).EvidenceSha256);
    }

    [Fact]
    public void Weak_forecast_preserves_negative_calibration_not_homologation()
    {
        var plan = Plan();
        var rows = Rows(plan).Select(r => r with { Probability = 0.5m }).ToArray();
        var result = Evaluate(plan, rows);
        Assert.True(result.StructurallyComplete);
        Assert.Contains("NO_IMPROVEMENT_OVER_BASELINE", result.Reasons);
        Assert.False(result.Calibration!.ResearchReviewEligible);
        Assert.False(result.TradingAuthorized);
    }
}
