using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RAC.Application;

namespace RAC.Tests;

public sealed class RacWorkloadEfficiencyAuditTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static string Hash(string input) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    private static readonly RacWorkloadBenchmarkContext Context = new(Hash("synthetic-host"), Hash("synthetic-work"),
        Hash("synthetic-measurement-method"), Hash("same-expected-output"), 10);
    private static Guid Pair(int number) => new(number, 0, 0, new byte[8]);

    private static RacWorkloadBenchmarkRun Run(bool candidate) => new(
        candidate ? Pair(102) : Pair(101), Hash(candidate ? "candidate" : "baseline"), Context,
        Enumerable.Range(1, 5).Select(i => new RacWorkloadBenchmarkSample(Pair(i),
            Now.AddMinutes(-20 + (candidate ? 10 : 0) + i), 10, 10, Context.ExpectedOutputSha256,
            TimeSpan.FromMilliseconds(i * (candidate ? 5 : 10)),
            TimeSpan.FromMilliseconds(candidate ? 2 : 5), candidate ? 800 : 1000,
            candidate ? null : 1m)).ToArray());

    private static RacWorkloadEfficiencyReport Evaluate(RacWorkloadBenchmarkRun? baseline = null,
        RacWorkloadBenchmarkRun? candidate = null) =>
        RacWorkloadEfficiencyAudit.Compare(baseline ?? Run(false), candidate ?? Run(true), Now, TimeSpan.FromHours(1));

    [Fact]
    public void PairedMetricsUseAllSuccessfulUnitsAndNearestRankQuantiles()
    {
        var result = Evaluate();
        Assert.True(result.Comparable);
        Assert.Equal(5, result.PairCount);
        Assert.Equal(30m, result.Baseline!.P50WallMilliseconds);
        Assert.Equal(50m, result.Baseline.P95WallMilliseconds);
        Assert.Equal(15m, result.Candidate!.P50WallMilliseconds);
        Assert.Equal(25m, result.Candidate.P95WallMilliseconds);
        Assert.Equal(50m / .15m, result.Baseline.UnitsPerSecond);
        Assert.Equal(.5m, result.Baseline.CpuMillisecondsPerUnit);
        Assert.Equal(100m, result.Baseline.AllocatedBytesPerUnit);
        Assert.Equal(.1m, result.Baseline.JoulesPerUnit);
        Assert.Null(result.Candidate.JoulesPerUnit);
        Assert.Equal(-25m, result.Delta!.P95WallMilliseconds);
        Assert.Equal(-20m, result.Delta.AllocatedBytesPerUnit);
        Assert.Null(result.Delta.JoulesPerUnit);
        Assert.False(result.OperationallyVerified);
        Assert.False(result.ActivationAuthorized);
    }

    [Fact]
    public void PairingAndOutputParityRequiredBeforeReportingComparativeMetrics()
    {
        var candidate = Run(true);
        var changed = candidate.Samples.ToArray();
        changed[0] = changed[0] with { OutputSha256 = Hash("different") };
        var result = Evaluate(candidate: candidate with { Samples = changed });
        Assert.False(result.Comparable);
        Assert.Null(result.Baseline);
        Assert.Null(result.Candidate);
        Assert.Null(result.Delta);
        Assert.Contains("OUTPUT_MISMATCH", result.Findings);

        changed = candidate.Samples.ToArray();
        changed[0] = changed[0] with { SucceededUnits = 9 };
        result = Evaluate(candidate: candidate with { Samples = changed });
        Assert.False(result.Comparable);
        Assert.Contains("WORKLOAD_NOT_COMPLETED", result.Findings);
        result = Evaluate(candidate: candidate with { Samples = candidate.Samples.Skip(1).ToArray() });
        Assert.False(result.Comparable);
        Assert.Contains("PAIR_SET_MISMATCH", result.Findings);
    }

    [Fact]
    public void DistinctRunsAndArtifactsAndIdenticalContextsAreRequired()
    {
        var baseline = Run(false);
        var candidate = Run(true);
        Assert.Contains("RUN_IDENTITY_CONFLICT",
            Evaluate(candidate: candidate with { RunId = baseline.RunId }).Findings);
        Assert.Contains("RUN_IDENTITY_CONFLICT",
            Evaluate(candidate: candidate with { ArtifactSha256 = baseline.ArtifactSha256 }).Findings);
        Assert.Contains("CONTEXT_MISMATCH",
            Evaluate(candidate: candidate with { Context = Context with { HardwareSha256 = Hash("other") } }).Findings);
        var samples = candidate.Samples.ToArray();
        samples[0] = samples[0] with { PairId = samples[1].PairId };
        Assert.Contains("DUPLICATE_PAIR", Evaluate(candidate: candidate with { Samples = samples }).Findings);
    }

    [Fact]
    public void InvalidAndStaleSamplesFailClosedAndDoNotTurnMissingIntoZero()
    {
        var candidate = Run(true);
        var samples = candidate.Samples.ToArray();
        samples[0] = samples[0] with { Wall = TimeSpan.Zero };
        Assert.Throws<ArgumentException>(() => Evaluate(candidate: candidate with { Samples = samples }));
        samples[0] = candidate.Samples[0] with { AllocatedBytes = -1 };
        Assert.Throws<ArgumentException>(() => Evaluate(candidate: candidate with { Samples = samples }));
        samples[0] = candidate.Samples[0] with { CompletedUtc = Now.AddHours(1) };
        Assert.Contains("STALE_OR_FUTURE_SAMPLE", Evaluate(candidate: candidate with { Samples = samples }).Findings);
        samples[0] = candidate.Samples[0] with { Cpu = null, AllocatedBytes = null };
        var result = Evaluate(candidate: candidate with { Samples = samples });
        Assert.True(result.Comparable);
        Assert.Null(result.Candidate!.CpuMillisecondsPerUnit);
        Assert.Null(result.Candidate.AllocatedBytesPerUnit);
        Assert.Null(result.Delta!.AllocatedBytesPerUnit);
    }

    [Fact]
    public void InputOrderDoesNotChangeMetricsOrEvidenceFingerprint()
    {
        var candidate = Run(true);
        var a = Evaluate();
        var b = Evaluate(candidate: candidate with { Samples = candidate.Samples.Reverse().ToArray() });
        Assert.Equal(a.EvidenceSha256, b.EvidenceSha256);
        Assert.Equal(a.Candidate, b.Candidate);
        Assert.Equal(a.Delta, b.Delta);
    }

    [Fact]
    public void MeasuresInnocuousLocalWorkloadWithoutClaimingPerformanceImprovement()
    {
        const int units = 100000;
        var output = Hash(((long)units * (units - 1) / 2).ToString(CultureInfo.InvariantCulture));
        var context = new RacWorkloadBenchmarkContext(Hash("local-fixture"), Hash("sum"), Hash("stopwatch-thread-gc"),
            output, units);
        static long SumLoop(int n)
        {
            long sum = 0;
            for (var j = 0; j < n; j++) sum += j;
            return sum;
        }
        static long SumEnumerable(int n) => Enumerable.Range(0, n).Sum(j => (long)j);
        _ = SumLoop(units);
        _ = SumEnumerable(units);
        RacWorkloadBenchmarkRun Measure(bool alternate)
        {
            var samples = new List<RacWorkloadBenchmarkSample>();
            for (var i = 1; i <= 5; i++)
            {
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                var sum = alternate ? SumEnumerable(units) : SumLoop(units);
                var wall = Stopwatch.GetElapsedTime(start);
                var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
                samples.Add(new(Pair(i), DateTimeOffset.UtcNow, units, units,
                    Hash(sum.ToString(CultureInfo.InvariantCulture)), wall, null, bytes, null));
            }
            return new(Guid.NewGuid(), Hash(alternate ? "enumerable-fixture" : "loop-fixture"), context, samples);
        }
        var baseline = Measure(false);
        var candidate = Measure(true);
        var result = RacWorkloadEfficiencyAudit.Compare(baseline, candidate, DateTimeOffset.UtcNow, TimeSpan.FromHours(1));
        Assert.True(result.Comparable);
        Assert.Equal(5, result.PairCount);
        Assert.True(result.Baseline!.UnitsPerSecond > 0);
        Assert.NotNull(result.Candidate!.AllocatedBytesPerUnit);
        Assert.Null(result.Delta!.CpuMillisecondsPerUnit);
        Assert.False(result.ActivationAuthorized);
        // No speed/allocations improvement threshold: shared machine timing is noisy.
    }

    [Fact]
    public void PairedWallVariationExposesDifferentOutcomesHiddenByMarginalQuantiles()
    {
        var baseline = Run(false);
        var candidate = Run(true);
        var candidateWallMilliseconds = new[] { 50, 10, 30, 20, 40 };
        candidate = candidate with
        {
            Samples = candidate.Samples.Select((sample, i) =>
                sample with { Wall = TimeSpan.FromMilliseconds(candidateWallMilliseconds[i]) }).ToArray()
        };

        var result = Evaluate(baseline, candidate);
        Assert.True(result.Comparable);
        Assert.Equal(0m, result.Delta!.P50WallMilliseconds);
        Assert.Equal(0m, result.Delta.P95WallMilliseconds);

        var variation = result.PairedVariation!;
        var distribution = variation.WallMilliseconds;
        Assert.Equal(-20m, distribution.Minimum);
        Assert.Equal(-10m, distribution.P50);
        Assert.Equal(40m, distribution.P95);
        Assert.Equal(40m, distribution.Maximum);
        Assert.Equal(3, distribution.LowerCount);
        Assert.Equal(1, distribution.EqualCount);
        Assert.Equal(1, distribution.HigherCount);
        Assert.Equal(5, distribution.LowerCount + distribution.EqualCount + distribution.HigherCount);
        Assert.False(result.OperationallyVerified);
        Assert.False(result.ActivationAuthorized);

        // Throughput differences are paired as well, and have opposite signs to wall times.
        var throughput = variation.UnitsPerSecond;
        Assert.Equal(-800m, throughput.Minimum);
        Assert.Equal(50m, throughput.P50);
        Assert.Equal(500m, throughput.P95);
        Assert.Equal(500m, throughput.Maximum);
        Assert.Equal(1, throughput.LowerCount);
        Assert.Equal(1, throughput.EqualCount);
        Assert.Equal(3, throughput.HigherCount);

        var reordered = Evaluate(
            baseline with { Samples = baseline.Samples.Reverse().ToArray() },
            candidate with { Samples = candidate.Samples.Reverse().ToArray() });
        Assert.Equal(result.PairedVariation, reordered.PairedVariation);
        Assert.Equal(result.EvidenceSha256, reordered.EvidenceSha256);
    }

    [Fact]
    public void PairedResourceVariationRequiresBothObservationsForEveryPairAndNormalizesByUnits()
    {
        var baseline = Run(false);
        var candidate = Run(true);
        var result = Evaluate(baseline, candidate);
        var variation = result.PairedVariation!;
        var cpu = variation.CpuMillisecondsPerUnit!;
        Assert.Equal(-.3m, cpu.Minimum);
        Assert.Equal(-.3m, cpu.P50);
        Assert.Equal(-.3m, cpu.P95);
        Assert.Equal(-.3m, cpu.Maximum);
        Assert.Equal(5, cpu.LowerCount);
        var allocations = variation.AllocatedBytesPerUnit!;
        Assert.Equal(-20m, allocations.Minimum);
        Assert.Equal(-20m, allocations.Maximum);

        Assert.Null(variation.JoulesPerUnit);
        candidate = candidate with { Samples = candidate.Samples.Select(s => s with { Joules = .25m }).ToArray() };
        var energy = Evaluate(baseline, candidate).PairedVariation!.JoulesPerUnit!;
        Assert.Equal(-.075m, energy.Minimum);
        Assert.Equal(-.075m, energy.Maximum);
        Assert.Equal(5, energy.LowerCount);

        var missing = candidate.Samples.ToArray();
        missing[2] = missing[2] with { Cpu = null, AllocatedBytes = null, Joules = null };
        result = Evaluate(baseline, candidate with { Samples = missing });
        Assert.True(result.Comparable);
        variation = result.PairedVariation!;
        Assert.NotNull(variation.WallMilliseconds);
        Assert.Null(variation.CpuMillisecondsPerUnit);
        Assert.Null(variation.AllocatedBytesPerUnit);
        Assert.Null(variation.JoulesPerUnit);
    }

    [Fact]
    public void IncomparableEvidenceCannotExposePairedVariation()
    {
        var candidate = Run(true);
        Assert.Null(Evaluate(candidate: candidate with { Samples = candidate.Samples.Skip(1).ToArray() }).PairedVariation);

        var invalid = candidate.Samples.ToArray();
        invalid[0] = invalid[0] with { OutputSha256 = Hash("unexpected-output") };
        Assert.Null(Evaluate(candidate: candidate with { Samples = invalid }).PairedVariation);

        invalid[0] = candidate.Samples[0] with { PairId = invalid[1].PairId };
        Assert.Null(Evaluate(candidate: candidate with { Samples = invalid }).PairedVariation);
    }
}
