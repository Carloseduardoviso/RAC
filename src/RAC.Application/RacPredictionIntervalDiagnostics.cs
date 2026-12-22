using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Offline synthetic method exercise over supplied intervals and observations.
/// No interval generation, inference, authenticated coverage claim or model authorization.
/// </summary>
public static class RacPredictionIntervalDiagnostics
{
    public sealed record Policy(string ScenarioId, string Mode, int SamplesPerWindow,
        decimal NominalCoverage, decimal BaselineLower, decimal BaselineUpper,
        decimal MaximumCoverageShortfall, decimal MaximumCoverageDrop, decimal MaximumScoreIncrease);

    public sealed record Observation(int Index, decimal Lower, decimal Upper, decimal Actual);

    public sealed record WindowMetrics(int Samples, int BelowCount, int AboveCount,
        decimal EmpiricalCoverage, decimal MeanIntervalWidth, decimal MeanIntervalScore,
        decimal BaselineEmpiricalCoverage, decimal BaselineMeanIntervalScore);

    public sealed record Assessment(string Status, bool Abstain, IReadOnlyList<string> Reasons,
        WindowMetrics? Reference, WindowMetrics? Holdout, decimal? CoverageDrop,
        decimal? ScoreIncrease, string? EvidenceSha256)
    {
        public bool ForecastAuthorized => false;
        public bool ConfidenceCoverageVerified => false;
        public bool DriftConfirmed => false;
        public bool ModelPromotionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    private const int MinSamples = 30;
    private const int MaxSamples = 1000;
    private const decimal MaxMagnitude = 1000000m;
    private const decimal MaxScore = 402000000m;

    public static Assessment Evaluate(Policy policy, IReadOnlyList<Observation>? observations)
    {
        if (policy is null || !ValidId(policy.ScenarioId) || policy.Mode != "SYNTHETIC_METHOD_ONLY" ||
            policy.SamplesPerWindow is < MinSamples or > MaxSamples ||
            policy.NominalCoverage is < 0.5m or > 0.99m ||
            !ValidValue(policy.BaselineLower) || !ValidValue(policy.BaselineUpper) ||
            policy.BaselineLower > policy.BaselineUpper ||
            policy.MaximumCoverageShortfall < 0m || policy.MaximumCoverageShortfall >= policy.NominalCoverage ||
            policy.MaximumCoverageDrop is < 0m or > 1m ||
            policy.MaximumScoreIncrease is < 0m or > MaxScore)
            return Blocked("INVALID_SYNTHETIC_PROTOCOL");
        if (observations is null || observations.Count > 2 * MaxSamples + 1)
            return Blocked("INVALID_CASE_COUNT");

        var rows = observations.ToArray();
        var cases = new Dictionary<int, Observation>();
        int expected = 2 * policy.SamplesPerWindow;
        var reasons = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row is null)
            {
                reasons.Add("INVALID_INTERVAL_OR_VALUE");
                continue;
            }
            if (row.Index < 0 || row.Index >= expected)
                reasons.Add("CASE_INDEX_OUTSIDE_PROTOCOL");
            else if (!cases.TryAdd(row.Index, row))
                reasons.Add("DUPLICATE_CASE");
            if (!ValidValue(row.Lower) || !ValidValue(row.Upper) || !ValidValue(row.Actual) ||
                row.Lower > row.Upper)
                reasons.Add("INVALID_INTERVAL_OR_VALUE");
        }
        if (cases.Count < expected)
            reasons.Add("MISSING_CASE");
        if (reasons.Count != 0)
            return Blocked(reasons.ToArray());

        var ordered = cases.Values.OrderBy(r => r.Index).ToArray();
        var reference = Measure(ordered.Take(policy.SamplesPerWindow), policy);
        var holdout = Measure(ordered.Skip(policy.SamplesPerWindow), policy);
        decimal coverageDrop = reference.EmpiricalCoverage - holdout.EmpiricalCoverage;
        decimal scoreIncrease = holdout.MeanIntervalScore - reference.MeanIntervalScore;
        decimal minimumCoverage = policy.NominalCoverage - policy.MaximumCoverageShortfall;

        if (reference.EmpiricalCoverage < minimumCoverage)
            reasons.Add("REFERENCE_COVERAGE_SHORTFALL");
        if (holdout.EmpiricalCoverage < minimumCoverage)
            reasons.Add("HOLDOUT_COVERAGE_SHORTFALL");
        if (reference.MeanIntervalScore >= reference.BaselineMeanIntervalScore)
            reasons.Add("REFERENCE_BASELINE_NOT_BEATEN");
        if (holdout.MeanIntervalScore >= holdout.BaselineMeanIntervalScore)
            reasons.Add("HOLDOUT_BASELINE_NOT_BEATEN");
        if (coverageDrop > policy.MaximumCoverageDrop)
            reasons.Add("COVERAGE_DETERIORATION");
        if (scoreIncrease > policy.MaximumScoreIncrease)
            reasons.Add("SCORE_DETERIORATION");

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_INTERVAL_DIAGNOSTIC_V1", policy.ScenarioId, policy.Mode, policy.SamplesPerWindow,
            Nominal = Number(policy.NominalCoverage),
            BaselineLower = Number(policy.BaselineLower), BaselineUpper = Number(policy.BaselineUpper),
            CoverageShortfall = Number(policy.MaximumCoverageShortfall),
            CoverageDrop = Number(policy.MaximumCoverageDrop), ScoreIncrease = Number(policy.MaximumScoreIncrease),
            Rows = ordered.Select(r => new
            {
                r.Index, Lower = Number(r.Lower), Upper = Number(r.Upper), Actual = Number(r.Actual)
            }).ToArray()
        })));
        bool abstain = reasons.Count != 0;
        return new(abstain ? "SYNTHETIC_DIAGNOSTIC_ABSTAIN" : "SYNTHETIC_DIAGNOSTIC_ONLY",
            abstain, Array.AsReadOnly(reasons.ToArray()), reference, holdout, coverageDrop, scoreIncrease, digest);
    }

    private static WindowMetrics Measure(IEnumerable<Observation> observations, Policy policy)
    {
        int below = 0, above = 0, baselineCovered = 0, count = 0;
        decimal width = 0m, score = 0m, baselineScore = 0m;
        decimal alpha = 1m - policy.NominalCoverage;
        foreach (var row in observations)
        {
            count++;
            if (row.Actual < row.Lower) below++;
            if (row.Actual > row.Upper) above++;
            if (row.Actual >= policy.BaselineLower && row.Actual <= policy.BaselineUpper)
                baselineCovered++;
            width += row.Upper - row.Lower;
            score += IntervalScore(row.Lower, row.Upper, row.Actual, alpha);
            baselineScore += IntervalScore(policy.BaselineLower, policy.BaselineUpper, row.Actual, alpha);
        }
        return new(count, below, above, (decimal)(count - below - above) / count,
            width / count, score / count, (decimal)baselineCovered / count, baselineScore / count);
    }

    // Closed interval. A point interval is valid, but its misses still incur penalty.
    private static decimal IntervalScore(decimal lower, decimal upper, decimal actual, decimal alpha)
    {
        decimal miss = actual < lower ? lower - actual : actual > upper ? actual - upper : 0m;
        return upper - lower + 2m * miss / alpha;
    }

    private static Assessment Blocked(params string[] reasons) =>
        new("SYNTHETIC_DIAGNOSTIC_ABSTAIN", true, Array.AsReadOnly(reasons),
            null, null, null, null, null);

    private static bool ValidValue(decimal value) => value is >= -MaxMagnitude and <= MaxMagnitude;
    private static bool ValidId(string? value) => value is { Length: > 0 and <= 80 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static string Number(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);
}
