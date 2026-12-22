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
        var backlog = await queue.ReadAsync(ct);
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(physical);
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
}
