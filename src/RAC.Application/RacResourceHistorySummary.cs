namespace RAC.Application;

/// <summary>
/// Descriptive history of explicitly supplied resource samples for one source.
/// Unknown observations stay unknown; sample means are not time-weighted.
/// No collection, planning, budget change, scheduling or authorization.
/// </summary>
public static class RacResourceHistorySummary
{
    private const int MaxSamples = 10_000;

    public sealed record Metric(int KnownCount, int UnknownCount, decimal? Minimum,
        decimal? Maximum, decimal? Mean);

    public sealed record Report(string SourceId, DateTimeOffset StartUtc, DateTimeOffset EndUtc,
        int SampleCount, Metric Cpu, Metric Ram, Metric Storage, Metric Gpu, Metric Vram, Metric Queue)
    {
        public bool IndependentEvidenceVerified => false;
        public bool BudgetChangeAuthorized => false;
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Report Summarize(string sourceId, DateTimeOffset start, DateTimeOffset end,
        IReadOnlyList<RacOperationalResourcePolicy.Snapshot> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (string.IsNullOrWhiteSpace(sourceId) || sourceId.Length > 100 ||
            sourceId != sourceId.Trim() || sourceId.Any(char.IsControl) ||
            start >= end || end - start > TimeSpan.FromDays(31) ||
            samples.Count > MaxSamples)
            throw new ArgumentException("Invalid history scope.");

        var frozen = samples.Take(MaxSamples + 1).ToArray();
        if (frozen.Length != samples.Count || frozen.Length > MaxSamples)
            throw new ArgumentException("Invalid history scope.", nameof(samples));

        var times = new HashSet<DateTimeOffset>();
        foreach (var sample in frozen)
        {
            if (sample is null || sample.SourceId != sourceId ||
                sample.ObservedUtc < start || sample.ObservedUtc > end || !times.Add(sample.ObservedUtc) ||
                new[] { sample.CpuPercent, sample.RamPercent, sample.StoragePercent, sample.GpuPercent,
                    sample.VramPercent }.Any(v => v is < 0 or > 100) ||
                sample.QueuedTasks is < 0 || sample.ActiveAgents < 0 || sample.PendingAgents < 0)
                throw new ArgumentException("Invalid or duplicate resource observation.", nameof(samples));
        }

        Metric Describe(Func<RacOperationalResourcePolicy.Snapshot, decimal?> selector)
        {
            var known = frozen.Select(selector).Where(v => v.HasValue).Select(v => v!.Value).ToArray();
            return known.Length == 0
                ? new(0, frozen.Length, null, null, null)
                : new(known.Length, frozen.Length - known.Length, known.Min(), known.Max(), known.Average());
        }

        return new Report(sourceId, start.ToUniversalTime(), end.ToUniversalTime(), frozen.Length,
            Describe(x => x.CpuPercent), Describe(x => x.RamPercent), Describe(x => x.StoragePercent),
            Describe(x => x.GpuPercent), Describe(x => x.VramPercent), Describe(x => (decimal?)x.QueuedTasks));
    }
}
