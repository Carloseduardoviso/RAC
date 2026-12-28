using RAC.Application;

namespace RAC.Infrastructure;

public sealed record RacResourceHostReading(string SourceId, DateTimeOffset ObservedUtc,
    decimal? CpuPercent, decimal? RamPercent, decimal? StoragePercent);

public sealed record RacResourceQueueReading(DateTimeOffset ObservedUtc, int OutstandingTasks,
    int ActiveAgents, int PendingAgents, string QueueEvidenceSha256);

public interface IRacHostResourceSource
{
    Task<RacResourceHostReading> ReadAsync(CancellationToken ct);
}

public interface IRacQueueResourceSource
{
    Task<RacResourceQueueReading> ReadAsync(CancellationToken ct);
}

/// <summary>
/// Composes resource observations without writing to SQL, starting workers,
/// authenticating telemetry, or changing any approved budget or risk limit.
/// Host capacity and queue pressure are advisory only.
/// </summary>
public sealed class RacOperationalResourceReader(IRacHostResourceSource host,
    IRacQueueResourceSource queue, TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    public sealed record Observation(RacOperationalResourcePolicy.Snapshot Snapshot,
        DateTimeOffset HostObservedUtc, DateTimeOffset QueueObservedUtc, string QueueEvidenceSha256,
        DateTimeOffset EvaluatedUtc);
    public sealed record Evaluation(Observation Observation, RacOperationalResourcePolicy.Assessment Assessment);

    public async Task<Observation> ReadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(queue);
        var physical = await host.ReadAsync(ct);
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(physical);
        var backlog = await queue.ReadAsync(ct);
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(backlog);
        if (backlog.OutstandingTasks < 0 || backlog.ActiveAgents < 0 || backlog.PendingAgents < 0 ||
            backlog.QueueEvidenceSha256 is not { Length: 64 } ||
            backlog.QueueEvidenceSha256.Any(c => !(c is >= '0' and <= '9' or >= 'A' and <= 'F')))
            throw new ArgumentException("Invalid queue observation.");

        // A recent queue snapshot must not make an older host reading appear
        // fresh, nor can a future timestamp in either source be hidden by min().
        var now = time.GetUtcNow();
        var earlier = physical.ObservedUtc < backlog.ObservedUtc ? physical.ObservedUtc : backlog.ObservedUtc;
        var later = physical.ObservedUtc > backlog.ObservedUtc ? physical.ObservedUtc : backlog.ObservedUtc;
        var observed = later > now ? later : earlier;
        return new(new RacOperationalResourcePolicy.Snapshot(physical.SourceId, observed.ToUniversalTime(),
            physical.CpuPercent, physical.RamPercent, physical.StoragePercent,
            null, null, backlog.OutstandingTasks, backlog.ActiveAgents, backlog.PendingAgents),
            physical.ObservedUtc.ToUniversalTime(), backlog.ObservedUtc.ToUniversalTime(), backlog.QueueEvidenceSha256, now.ToUniversalTime());
    }

    public async Task<Evaluation> EvaluateAsync(RacOperationalResourcePolicy.Limits limits,
        RacOrganizationCapacityPolicy.Limits capacityLimits,
        RacOrganizationCapacityPolicy.Snapshot capacitySnapshot, long requestedBudget, CancellationToken ct)
    {
        var observation = await ReadAsync(ct);
        return new(observation,RacOperationalResourcePolicy.Evaluate(limits,observation.Snapshot,
            capacityLimits,capacitySnapshot,observation.EvaluatedUtc,requestedBudget));
    }

    public sealed record History(RacResourceHistorySummary.Report Summary,
        IReadOnlyList<Observation> Observations);

    /// <summary>
    /// One explicitly requested, bounded read-only history. Uses the same
    /// physical and queue readers; does not start a scheduler or decide work.
    /// </summary>
    public async Task<History> ReadHistoryAsync(int sampleCount, TimeSpan spacing, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (sampleCount is < 2 or > 12 || spacing < TimeSpan.FromMilliseconds(100) ||
            spacing > TimeSpan.FromSeconds(5))
            throw new ArgumentException("Invalid resource history window.");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var token = deadline.Token;
        var started = time.GetUtcNow();
        var observations = new List<Observation>(sampleCount);

        for (var i = 0; i < sampleCount; i++)
        {
            token.ThrowIfCancellationRequested();
            if (i > 0) await Task.Delay(spacing, token);
            token.ThrowIfCancellationRequested();
            var observation = await ReadAsync(token).WaitAsync(token);
            if (observations.Count > 0 &&
                (observation.HostObservedUtc <= observations[^1].HostObservedUtc ||
                 observation.QueueObservedUtc <= observations[^1].QueueObservedUtc))
                throw new InvalidOperationException("Resource history observations must advance.");
            observations.Add(observation);
        }

        token.ThrowIfCancellationRequested();
        var ended = time.GetUtcNow();
        if (observations.Any(o => o.HostObservedUtc < started || o.HostObservedUtc > ended ||
                                  o.QueueObservedUtc < started || o.QueueObservedUtc > ended))
            throw new InvalidOperationException("Observation outside history window.");
        var report = RacResourceHistorySummary.Summarize(observations[0].Snapshot.SourceId,
            started, ended, observations.Select(o => o.Snapshot).ToArray());
        token.ThrowIfCancellationRequested();
        return new(report, Array.AsReadOnly(observations.ToArray()));
    }

    public sealed record WorkReview(IReadOnlyList<Observation> Observations,
        RacOperationalWorkPlanner.Plan WorkPlan, IReadOnlyList<string> EvidenceWarnings)
    {
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
        public bool SuspensionAuthorized => false;
    }

    /// <summary>
    /// Samples explicitly requested read-only resource observations over one
    /// bounded window, then delegates the advisory decision to the work planner.
    /// No retry, scheduler, telemetry authentication, or queue mutation.
    /// </summary>
    public async Task<WorkReview> ReviewWorkAsync(RacOperationalWorkPlanner.Limits limits,
        RacOperationalResourcePolicy.Limits resourceLimits,
        RacOrganizationCapacityPolicy.Limits capacityLimits,
        RacOrganizationCapacityPolicy.Snapshot capacitySnapshot, long requestedBudget,
        IReadOnlyList<RacAgentTask> tasks, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(resourceLimits);
        ArgumentNullException.ThrowIfNull(capacityLimits);
        ArgumentNullException.ThrowIfNull(capacitySnapshot);
        ArgumentNullException.ThrowIfNull(tasks);
        // Explicit, bounded collection. Validate before reading either source.
        if (limits.MaxConcurrentTasks is < 1 or > 1000 ||
            limits.ReservedCriticalSlots < 1 || limits.ReservedCriticalSlots > limits.MaxConcurrentTasks ||
            limits.MaxOptionalBatch < 0 || limits.MaxOptionalBatch > limits.MaxConcurrentTasks ||
            limits.RequiredHeadroomSamples is < 2 or > 12 ||
            limits.MinimumSampleSpacing < TimeSpan.FromMilliseconds(100) ||
            limits.MinimumSampleSpacing > TimeSpan.FromSeconds(5) ||
            resourceLimits.MaxAge <= TimeSpan.Zero || resourceLimits.MaxAge > TimeSpan.FromDays(1) ||
            limits.MinimumSampleSpacing.Ticks > resourceLimits.MaxAge.Ticks / (limits.RequiredHeadroomSamples - 1) ||
            resourceLimits.QueueLimit <= 0 ||
            new[] { resourceLimits.CpuLimitPercent, resourceLimits.RamLimitPercent, resourceLimits.StorageLimitPercent,
                resourceLimits.GpuLimitPercent, resourceLimits.VramLimitPercent }.Any(x => x <= 0 || x > 100) ||
            tasks.Count > 10000)
            throw new ArgumentException("Invalid resource collection window.");

        var frozenTasks = tasks.ToArray();
        if (frozenTasks.Length > 10000 || frozenTasks.Any(x => x is null))
            throw new ArgumentException("Invalid resource planning tasks.");
        _ = RacOrganizationCapacityPolicy.Evaluate(capacityLimits, capacitySnapshot, time.GetUtcNow(), requestedBudget);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var token = deadline.Token;
        var observations = new List<Observation>(limits.RequiredHeadroomSamples);

        try
        {
            for (var i = 0; i < limits.RequiredHeadroomSamples; i++)
            {
                token.ThrowIfCancellationRequested();
                // WaitAsync enforces cancellation even if a source fails to
                // honor its token. No subsequent source call is started.
                observations.Add(await ReadAsync(token).WaitAsync(token));
                if (i + 1 < limits.RequiredHeadroomSamples)
                    await Task.Delay(limits.MinimumSampleSpacing, time, token);
            }

            token.ThrowIfCancellationRequested();
            var now = time.GetUtcNow();
            var warnings = InspectWindow(observations, now, limits.MinimumSampleSpacing);
            // Validate every declared observation, including those denied for
            // lineage or timing. No malformed old observation is silently dropped.
            foreach (var observation in observations)
                _ = RacOperationalResourcePolicy.Evaluate(resourceLimits, observation.Snapshot,
                    capacityLimits, capacitySnapshot, now, requestedBudget);

            // When continuity cannot be proved, let the existing planner assess
            // the last reading only: its required >=2 observations prevents
            // admitting optional work, while critical and recovery decisions remain visible.
            var samples = warnings.Count == 0
                ? observations.Select(x => x.Snapshot).ToArray()
                : new[] { observations[^1].Snapshot };
            var plan = RacOperationalWorkPlanner.Evaluate(limits, resourceLimits, samples,
                capacityLimits, capacitySnapshot, now, requestedBudget, frozenTasks);
            token.ThrowIfCancellationRequested();
            return new(observations.AsReadOnly(), plan, warnings.AsReadOnly());
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException("Resource review window exceeded its collection deadline.", ex);
        }
    }

    private static List<string> InspectWindow(IReadOnlyList<Observation> observations,
        DateTimeOffset now, TimeSpan minimumSpacing)
    {
        var warnings = new List<string>();
        void Warn(string reason)
        {
            if (!warnings.Contains(reason, StringComparer.Ordinal)) warnings.Add(reason);
        }

        var first = observations[0];
        for (var i = 0; i < observations.Count; i++)
        {
            var sample = observations[i];
            if (sample.Snapshot.SourceId != first.Snapshot.SourceId)
                Warn("HOST_SOURCE_CHANGED");
            if (sample.QueueEvidenceSha256 != first.QueueEvidenceSha256)
                Warn("QUEUE_EVIDENCE_CHANGED");
            if (sample.Snapshot.QueuedTasks != first.Snapshot.QueuedTasks ||
                sample.Snapshot.ActiveAgents != first.Snapshot.ActiveAgents ||
                sample.Snapshot.PendingAgents != first.Snapshot.PendingAgents)
                Warn("QUEUE_COUNTS_CHANGED");
            // Reading applies sequential host -> queue -> evaluate timing.
            // A source timestamp in the future at its own evaluation cannot
            // become acceptable merely because the next sample is later.
            if (sample.HostObservedUtc == default || sample.QueueObservedUtc == default ||
                sample.EvaluatedUtc == default || sample.HostObservedUtc > sample.QueueObservedUtc ||
                sample.QueueObservedUtc > sample.EvaluatedUtc || sample.EvaluatedUtc > now)
                Warn("OBSERVATION_CLOCK_INCONSISTENT");

            if (i == 0) continue;
            var prior = observations[i - 1];
            var hostSpacing = sample.HostObservedUtc - prior.HostObservedUtc;
            var queueSpacing = sample.QueueObservedUtc - prior.QueueObservedUtc;
            if (hostSpacing <= TimeSpan.Zero || queueSpacing <= TimeSpan.Zero ||
                sample.EvaluatedUtc <= prior.EvaluatedUtc)
                Warn("OBSERVATION_NOT_MONOTONIC");
            if (hostSpacing < minimumSpacing || queueSpacing < minimumSpacing)
                Warn("COMPONENT_SPACING_INSUFFICIENT");
        }
        return warnings;
    }

}
