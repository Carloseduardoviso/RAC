using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Research-only structural protocol for a predeclared binary forecast cohort.
/// Digests are reproducible identities, not proof of preregistration, authenticity or independence.
/// </summary>
public static class ResearchCalibrationCohort
{
    public sealed record Case(string EventId, DateTimeOffset TargetUtc);
    public sealed record Plan(string TaskId, string ModelVersion, DateTimeOffset FrozenUtc,
        DateTimeOffset HoldoutStartsUtc, DateTimeOffset HoldoutEndsUtc, decimal BaselineProbability,
        IReadOnlyList<Case> Cases);
    public sealed record Row(string EventId, string TaskId, string ModelVersion,
        DateTimeOffset ForecastPublishedUtc, DateTimeOffset TargetUtc, DateTimeOffset OutcomePublishedUtc,
        decimal Probability, bool OutcomeOccurred, bool OutOfSample, bool SourceVerified,
        string ForecastArtifactSha256, string OutcomeArtifactSha256);
    public sealed record Result(bool StructurallyComplete, string[] Reasons,
        ResearchForecastCalibration.Assessment? Calibration, string? EvidenceSha256)
    {
        public bool IndependentEvidenceVerified => false;
        public bool TradingAuthorized => false;
    }

    public static string Freeze(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!ValidId(plan.TaskId) || !ValidId(plan.ModelVersion) ||
            plan.FrozenUtc == default || plan.FrozenUtc >= plan.HoldoutStartsUtc ||
            plan.HoldoutStartsUtc >= plan.HoldoutEndsUtc ||
            plan.BaselineProbability is < 0m or > 1m ||
            plan.Cases is null || plan.Cases.Count < ResearchForecastCalibration.MinimumSampleSize ||
            plan.Cases.Count > ResearchAbstentionAudit.MaximumObservations)
            throw new ArgumentException("Invalid predeclared cohort plan.", nameof(plan));

        var cases = plan.Cases.ToArray();
        if (cases.Any(c => c is null || !ValidId(c.EventId) ||
                c.TargetUtc <= plan.HoldoutStartsUtc || c.TargetUtc > plan.HoldoutEndsUtc) ||
            cases.Select(c => c.EventId).Distinct(StringComparer.Ordinal).Count() != cases.Length ||
            cases.Select(c => c.TargetUtc).Distinct().Count() != cases.Length)
            throw new ArgumentException("Invalid or duplicate cohort event.", nameof(plan));

        return Hash(new
        {
            Schema = "RAC_CALIBRATION_COHORT_V1",
            plan.TaskId,
            plan.ModelVersion,
            Frozen = Time(plan.FrozenUtc),
            Start = Time(plan.HoldoutStartsUtc),
            End = Time(plan.HoldoutEndsUtc),
            Baseline = Number(plan.BaselineProbability),
            Cases = cases.OrderBy(c => c.EventId, StringComparer.Ordinal)
                .Select(c => new { c.EventId, Target = Time(c.TargetUtc) }).ToArray()
        });
    }

    public static Result Evaluate(Plan plan, string expectedManifestSha256,
        IReadOnlyList<Row>? rows, DateTimeOffset evaluatedUtc)
    {
        var reasons = new SortedSet<string>(StringComparer.Ordinal);
        if (plan is null || plan.Cases is null || plan.Cases.Count > ResearchAbstentionAudit.MaximumObservations)
            return Blocked("INVALID_COHORT_PLAN");
        string manifest;
        try
        {
            // Snapshot the manifest so subsequent validation uses the same collection.
            plan = plan with { Cases = plan.Cases.ToArray() };
            manifest = Freeze(plan);
        }
        catch (ArgumentException)
        {
            return Blocked("INVALID_COHORT_PLAN");
        }

        if (!ValidDigest(expectedManifestSha256) ||
            !string.Equals(manifest, expectedManifestSha256, StringComparison.OrdinalIgnoreCase))
            reasons.Add("MANIFEST_MISMATCH");
        if (evaluatedUtc < plan.HoldoutEndsUtc)
            reasons.Add("HOLDOUT_NOT_COMPLETE");
        if (rows is null || rows.Count > ResearchAbstentionAudit.MaximumObservations)
            return Blocked(reasons.Append("INVALID_COHORT_ROWS").ToArray());

        var materialized = rows.ToArray();
        var expected = plan.Cases.ToDictionary(c => c.EventId, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in materialized)
        {
            if (row is null || !ValidId(row.EventId))
            {
                reasons.Add("INVALID_EVENT_ROW");
                continue;
            }
            if (!seen.Add(row.EventId))
                reasons.Add("DUPLICATE_EVENT_ROW");
            if (!expected.TryGetValue(row.EventId, out var target))
                reasons.Add("UNREGISTERED_EVENT_ROW");
            else if (row.TargetUtc != target.TargetUtc)
                reasons.Add("EVENT_BINDING_MISMATCH");
            if (row.TaskId != plan.TaskId || row.ModelVersion != plan.ModelVersion)
                reasons.Add("EVENT_BINDING_MISMATCH");
            if (row.ForecastPublishedUtc < plan.HoldoutStartsUtc ||
                row.ForecastPublishedUtc >= row.TargetUtc ||
                row.ForecastPublishedUtc > evaluatedUtc)
                reasons.Add("INVALID_FORECAST_PUBLICATION");
            if (row.OutcomePublishedUtc < row.TargetUtc ||
                row.OutcomePublishedUtc > evaluatedUtc)
                reasons.Add("INVALID_OUTCOME_PUBLICATION");
            if (row.Probability is < 0m or > 1m)
                reasons.Add("INVALID_FORECAST_PROBABILITY");
            if (!row.OutOfSample)
                reasons.Add("IN_SAMPLE_OBSERVATION");
            if (!row.SourceVerified)
                reasons.Add("UNVERIFIED_OUTCOME_SOURCE");
            if (!ValidDigest(row.ForecastArtifactSha256) || !ValidDigest(row.OutcomeArtifactSha256))
                reasons.Add("INVALID_ARTIFACT_DIGEST");
        }
        if (expected.Keys.Any(id => !seen.Contains(id)))
            reasons.Add("MISSING_EVENT_ROW");

        if (reasons.Count != 0)
            return Blocked(reasons.ToArray());

        var ordered = materialized.OrderBy(r => r.EventId, StringComparer.Ordinal).ToArray();
        var observations = ordered.Select(r => new ResearchForecastCalibration.Observation(
            r.ForecastPublishedUtc, r.OutcomePublishedUtc, r.Probability, r.OutcomeOccurred,
            r.OutOfSample, r.SourceVerified)).ToArray();
        var calibration = ResearchForecastCalibration.Evaluate(
            observations, plan.BaselineProbability, evaluatedUtc);
        var digest = Hash(new
        {
            Schema = "RAC_CALIBRATION_COHORT_EVIDENCE_V1",
            Manifest = manifest,
            Evaluated = Time(evaluatedUtc),
            Rows = ordered.Select(r => new
            {
                r.EventId,
                r.TaskId,
                r.ModelVersion,
                ForecastPublished = Time(r.ForecastPublishedUtc),
                Target = Time(r.TargetUtc),
                OutcomePublished = Time(r.OutcomePublishedUtc),
                Probability = Number(r.Probability),
                r.OutcomeOccurred,
                r.OutOfSample,
                r.SourceVerified,
                ForecastDigest = r.ForecastArtifactSha256.ToUpperInvariant(),
                OutcomeDigest = r.OutcomeArtifactSha256.ToUpperInvariant()
            }).ToArray()
        });
        return new(true, calibration.Reasons, calibration, digest);
    }

    private static Result Blocked(params string[] reasons) =>
        new(false, reasons.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(), null, null);

    private static bool ValidId(string? value) =>
        value is { Length: > 0 and <= 128 } &&
        value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.');

    private static bool ValidDigest(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
    private static string Number(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);
    private static string Hash<T>(T value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
