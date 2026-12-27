using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

public sealed record RacWorkloadBenchmarkContext(string HardwareSha256, string WorkloadSha256,
    string MethodSha256, string ExpectedOutputSha256, int ExpectedUnits);

public sealed record RacWorkloadBenchmarkSample(Guid PairId, DateTimeOffset CompletedUtc, int AttemptedUnits,
    int SucceededUnits, string OutputSha256, TimeSpan Wall, TimeSpan? Cpu, long? AllocatedBytes, decimal? Joules);

public sealed record RacWorkloadBenchmarkRun(Guid RunId, string ArtifactSha256,
    RacWorkloadBenchmarkContext Context, IReadOnlyList<RacWorkloadBenchmarkSample> Samples);

public sealed record RacWorkloadEfficiencyMetrics(decimal P50WallMilliseconds, decimal P95WallMilliseconds,
    decimal UnitsPerSecond, decimal? CpuMillisecondsPerUnit, decimal? AllocatedBytesPerUnit, decimal? JoulesPerUnit);

/// <summary>Nearest-rank distribution of candidate minus baseline measurements for complete pairs.
/// Counts are descriptive directions, not assertions of improvement or statistical significance.</summary>
public sealed record RacPairedMetricDeltaDistribution(decimal Minimum, decimal P50, decimal P95, decimal Maximum,
    int LowerCount, int EqualCount, int HigherCount);

public sealed record RacPairedEfficiencyVariation(RacPairedMetricDeltaDistribution WallMilliseconds,
    RacPairedMetricDeltaDistribution UnitsPerSecond,
    RacPairedMetricDeltaDistribution? CpuMillisecondsPerUnit,
    RacPairedMetricDeltaDistribution? AllocatedBytesPerUnit,
    RacPairedMetricDeltaDistribution? JoulesPerUnit);

public sealed record RacWorkloadEfficiencyReport(bool Comparable, int PairCount,
    RacWorkloadEfficiencyMetrics? Baseline, RacWorkloadEfficiencyMetrics? Candidate,
    RacWorkloadEfficiencyMetrics? Delta, IReadOnlyList<string> Findings, string EvidenceSha256)
{
    public RacPairedEfficiencyVariation? PairedVariation { get; internal init; }
    public bool OperationallyVerified => false;
    public bool ActivationAuthorized => false;
}

/// <summary>Descriptive paired workload comparison. Inputs are declared observations, not verified telemetry.</summary>
public static class RacWorkloadEfficiencyAudit
{
    private const int MinimumPairs = 5;
    private const int MaximumSamples = 1000;
    private const int MaximumUnits = 1_000_000_000;
    private const decimal MaximumJoules = 1_000_000_000_000m;

    public static RacWorkloadEfficiencyReport Compare(RacWorkloadBenchmarkRun baseline,
        RacWorkloadBenchmarkRun candidate, DateTimeOffset asOfUtc, TimeSpan maxEvidenceAge)
    {
        if (asOfUtc == default || maxEvidenceAge <= TimeSpan.Zero || maxEvidenceAge > TimeSpan.FromDays(30))
            throw new ArgumentException("Invalid benchmark evidence boundary.");
        asOfUtc = asOfUtc.ToUniversalTime();
        // Copy input before evaluation, ensuring the report and its fingerprint use the same observations.
        baseline = CopyAndValidate(baseline);
        candidate = CopyAndValidate(candidate);
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        if (baseline.RunId == candidate.RunId || baseline.ArtifactSha256 == candidate.ArtifactSha256)
            findings.Add("RUN_IDENTITY_CONFLICT");
        if (baseline.Context != candidate.Context) findings.Add("CONTEXT_MISMATCH");

        var baselinePairs = baseline.Samples.Select(x => x.PairId).ToHashSet();
        var candidatePairs = candidate.Samples.Select(x => x.PairId).ToHashSet();
        if (baselinePairs.Count != baseline.Samples.Count || candidatePairs.Count != candidate.Samples.Count)
            findings.Add("DUPLICATE_PAIR");
        if (!baselinePairs.SetEquals(candidatePairs)) findings.Add("PAIR_SET_MISMATCH");
        var pairCount = baselinePairs.Intersect(candidatePairs).Count();
        if (pairCount < MinimumPairs) findings.Add("INSUFFICIENT_PAIRS");

        foreach (var run in new[] { baseline, candidate })
            foreach (var sample in run.Samples)
            {
                if (sample.CompletedUtc > asOfUtc || asOfUtc - sample.CompletedUtc > maxEvidenceAge)
                    findings.Add("STALE_OR_FUTURE_SAMPLE");
                if (sample.AttemptedUnits != run.Context.ExpectedUnits || sample.SucceededUnits != sample.AttemptedUnits)
                    findings.Add("WORKLOAD_NOT_COMPLETED");
                if (sample.OutputSha256 != run.Context.ExpectedOutputSha256)
                    findings.Add("OUTPUT_MISMATCH");
            }

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_WORKLOAD_EFFICIENCY_V1", AsOfUtc = asOfUtc, MaxEvidenceAgeTicks = maxEvidenceAge.Ticks,
            Baseline = Canonical(baseline), Candidate = Canonical(candidate)
        })));
        if (findings.Count != 0)
            return new(false, pairCount, null, null, null, Array.AsReadOnly(findings.ToArray()), digest);
        var b = Measure(baseline.Samples);
        var c = Measure(candidate.Samples);
        return new(true, pairCount, b, c,
            new(c.P50WallMilliseconds - b.P50WallMilliseconds, c.P95WallMilliseconds - b.P95WallMilliseconds,
                c.UnitsPerSecond - b.UnitsPerSecond, c.CpuMillisecondsPerUnit - b.CpuMillisecondsPerUnit,
                c.AllocatedBytesPerUnit - b.AllocatedBytesPerUnit, c.JoulesPerUnit - b.JoulesPerUnit),
            Array.Empty<string>(), digest)
        {
            PairedVariation = MeasurePaired(baseline, candidate)
        };
    }

    private static RacWorkloadBenchmarkRun CopyAndValidate(RacWorkloadBenchmarkRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var context = run.Context;
        if (context is null || !Digest(context.HardwareSha256) || !Digest(context.WorkloadSha256) ||
            !Digest(context.MethodSha256) || !Digest(context.ExpectedOutputSha256) ||
            context.ExpectedUnits is < 1 or > MaximumUnits || run.RunId == Guid.Empty ||
            !Digest(run.ArtifactSha256) || run.Samples is null || run.Samples.Count > MaximumSamples)
            throw new ArgumentException("Invalid benchmark run.");
        var samples = run.Samples.Take(MaximumSamples + 1).ToArray();
        if (samples.Length > MaximumSamples || samples.Any(s => s is null || s.PairId == Guid.Empty ||
            s.CompletedUtc == default || s.AttemptedUnits is < 1 or > MaximumUnits || s.SucceededUnits < 0 ||
            s.SucceededUnits > s.AttemptedUnits || !Digest(s.OutputSha256) || s.Wall <= TimeSpan.Zero ||
            s.Wall > TimeSpan.FromDays(1) || s.Cpu < TimeSpan.Zero || s.Cpu > TimeSpan.FromDays(365) ||
            s.AllocatedBytes < 0 || s.Joules is < 0 or > MaximumJoules))
            throw new ArgumentException("Invalid benchmark sample.");
        return run with { Samples = Array.AsReadOnly(samples.Select(s => s with
            { CompletedUtc = s.CompletedUtc.ToUniversalTime() }).ToArray()) };
    }

    private static RacWorkloadEfficiencyMetrics Measure(IReadOnlyList<RacWorkloadBenchmarkSample> samples)
    {
        var times = samples.Select(s => (decimal)s.Wall.Ticks).Order().ToArray();
        var units = samples.Sum(s => (decimal)s.SucceededUnits);
        decimal Rank(decimal percentile) => times[(int)decimal.Ceiling(times.Length * percentile) - 1] /
            TimeSpan.TicksPerMillisecond;
        return new(Rank(.5m), Rank(.95m), units / (times.Sum() / TimeSpan.TicksPerSecond),
            samples.All(s => s.Cpu.HasValue) ? samples.Sum(s => (decimal)s.Cpu!.Value.Ticks) / TimeSpan.TicksPerMillisecond / units : null,
            samples.All(s => s.AllocatedBytes.HasValue) ? samples.Sum(s => (decimal)s.AllocatedBytes!.Value) / units : null,
            samples.All(s => s.Joules.HasValue) ? samples.Sum(s => s.Joules!.Value) / units : null);
    }

    private static RacPairedEfficiencyVariation MeasurePaired(RacWorkloadBenchmarkRun baseline,
        RacWorkloadBenchmarkRun candidate)
    {
        // Compare() reaches here only when PairId sets are unique and identical, and every pair
        // has the same successful workload size and expected output.
        var byId = candidate.Samples.ToDictionary(s => s.PairId);
        var pairs = baseline.Samples.Select(s => (Baseline: s, Candidate: byId[s.PairId])).ToArray();

        RacPairedMetricDeltaDistribution? Optional(Func<RacWorkloadBenchmarkSample, decimal?> read,
            decimal divisor = 1m)
        {
            var differences = new List<(decimal Delta, int Direction)>(pairs.Length);
            foreach (var pair in pairs)
            {
                var b = read(pair.Baseline);
                var c = read(pair.Candidate);
                if (!b.HasValue || !c.HasValue) return null;
                differences.Add(((c.Value - b.Value) / (divisor * pair.Baseline.SucceededUnits),
                    c.Value.CompareTo(b.Value)));
            }
            return Distribution(differences);
        }

        var wall = Distribution(pairs.Select(p =>
            (((decimal)p.Candidate.Wall.Ticks - p.Baseline.Wall.Ticks) / TimeSpan.TicksPerMillisecond,
                p.Candidate.Wall.Ticks.CompareTo(p.Baseline.Wall.Ticks))));
        var throughput = Distribution(pairs.Select(p =>
        {
            // Difference of the two pair rates, expressed directly to avoid subtracting
            // individually rounded decimal quotients. Equal work makes direction inverse to wall.
            decimal b = p.Baseline.Wall.Ticks;
            decimal c = p.Candidate.Wall.Ticks;
            var delta = p.Baseline.SucceededUnits * (decimal)TimeSpan.TicksPerSecond * (b - c) / (b * c);
            return (delta, b.CompareTo(c));
        }));

        return new(wall, throughput, Optional(s => s.Cpu?.Ticks, TimeSpan.TicksPerMillisecond),
            Optional(s => s.AllocatedBytes), Optional(s => s.Joules));
    }

    private static RacPairedMetricDeltaDistribution Distribution(IEnumerable<(decimal Delta, int Direction)> differences)
    {
        var values = differences.ToArray();
        var ordered = values.Select(x => x.Delta).Order().ToArray();
        decimal Rank(decimal percentile) => ordered[(int)decimal.Ceiling(ordered.Length * percentile) - 1];

        // Use raw measurement direction even if a very small normalized delta rounds to zero.
        return new(ordered[0], Rank(.5m), Rank(.95m), ordered[^1],
            values.Count(x => x.Direction < 0), values.Count(x => x.Direction == 0),
            values.Count(x => x.Direction > 0));
    }

    private static object Canonical(RacWorkloadBenchmarkRun run) => new
    {
        run.RunId, run.ArtifactSha256, run.Context,
        // Sort every canonical record, even conflicting duplicates, so reordering cannot change the fingerprint.
        Samples = run.Samples.Select(s => JsonSerializer.Serialize(new
        {
            s.PairId, s.CompletedUtc, s.AttemptedUnits, s.SucceededUnits, s.OutputSha256,
            WallTicks = s.Wall.Ticks, CpuTicks = s.Cpu?.Ticks, s.AllocatedBytes,
            Joules = s.Joules?.ToString("G29", CultureInfo.InvariantCulture)
        })).Order(StringComparer.Ordinal).ToArray()
    };

    private static bool Digest(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
