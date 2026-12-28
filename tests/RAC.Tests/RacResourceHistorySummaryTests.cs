using RAC.Application;
using Xunit;

public sealed class RacResourceHistorySummaryTests
{
    private static readonly DateTimeOffset Start = new(2026,12,28,0,0,0,TimeSpan.Zero);
    private static RacOperationalResourcePolicy.Snapshot Sample(int minute, decimal? cpu, decimal? ram,
        decimal? storage = null, decimal? gpu = null, decimal? vram = null, int? queue = null)
        => new("fixture-host", Start.AddMinutes(minute), cpu, ram, storage, gpu, vram, queue, 2, 1);

    [Fact]
    public void SummarizesKnownObservationsAndCoverageWithoutInventingUnknowns()
    {
        var report = RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10),
            [Sample(1, 0, 40, 60, queue: 2), Sample(2, 100, null, 70, queue: 4), Sample(3, 50, 20)]);
        Assert.Equal(3, report.SampleCount);
        Assert.Equal(0m, report.Cpu.Minimum);
        Assert.Equal(100m, report.Cpu.Maximum);
        Assert.Equal(50m, report.Cpu.Mean);
        Assert.Equal(3, report.Cpu.KnownCount);
        Assert.Equal(2, report.Ram.KnownCount);
        Assert.Equal(1, report.Ram.UnknownCount);
        Assert.Equal(30m, report.Ram.Mean);
        Assert.Equal(65m, report.Storage.Mean);
        Assert.Equal(3m, report.Queue.Mean);
        Assert.Equal(0, report.Gpu.KnownCount);
        Assert.Equal(3, report.Gpu.UnknownCount);
        Assert.Null(report.Gpu.Mean);
        Assert.Null(report.Vram.Maximum);
    }

    [Fact]
    public void EmptyWindowIsExplicitlyUnobserved()
    {
        var report = RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), []);
        Assert.Equal(0, report.SampleCount);
        Assert.Null(report.Cpu.Minimum);
        Assert.Null(report.Queue.Mean);
        Assert.False(report.IndependentEvidenceVerified);
        Assert.False(report.BudgetChangeAuthorized);
        Assert.False(report.ExecutionAuthorized);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void OrderDoesNotChangeDescriptiveStatistics()
    {
        var ordered = new[] { Sample(1, 10, 10), Sample(2, 30, 30), Sample(3, 20, 20) };
        var a = RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), ordered);
        var b = RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), ordered.Reverse().ToArray());
        Assert.Equal(a, b);
    }

    [Fact]
    public void RejectsWrongSourceDuplicateTimestampAndOutOfWindowSamples()
    {
        var x = Sample(1, 10, 20);
        Assert.Throws<ArgumentException>(() => RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), [x with { SourceId = "other" }]));
        Assert.Throws<ArgumentException>(() => RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), [x, x]));
        Assert.Throws<ArgumentException>(() => RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), [Sample(-1, 10, 10)]));
        Assert.Throws<ArgumentException>(() => RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), [Sample(11, 10, 10)]));
    }

    [Fact]
    public void RejectsInvalidWindowAndInvalidMetricRatherThanConvertingToZero()
    {
        Assert.Throws<ArgumentException>(() => RacResourceHistorySummary.Summarize("fixture-host", Start, Start, []));
        Assert.Throws<ArgumentException>(() => RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddDays(32), []));
        Assert.Throws<ArgumentException>(() => RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), [Sample(1, -1, 20)]));
        Assert.Throws<ArgumentException>(() => RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), [Sample(1, 10, 101)]));
        Assert.Throws<ArgumentException>(() => RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10), [Sample(1, 10, 20, queue: -1)]));
    }

    [Fact]
    public void AcceptsBothWindowEndpointsAndSingleKnownZero()
    {
        var report = RacResourceHistorySummary.Summarize("fixture-host", Start, Start.AddMinutes(10),
            [Sample(0, null, 0), Sample(10, null, null)]);
        Assert.Equal(2, report.SampleCount);
        Assert.Equal(1, report.Ram.KnownCount);
        Assert.Equal(0m, report.Ram.Maximum);
        Assert.Null(report.Cpu.Maximum);
    }
}
