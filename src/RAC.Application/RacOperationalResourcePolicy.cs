namespace RAC.Application;

/// <summary>
/// Read-only resource envelope for advisory organization planning. Observations
/// and thresholds are declared inputs, not authenticated telemetry or approval.
/// Pressure never authorizes suspending a critical worker or executing a trade.
/// </summary>
public static class RacOperationalResourcePolicy
{
    public sealed record Limits(TimeSpan MaxAge, decimal CpuLimitPercent, decimal RamLimitPercent,
        decimal StorageLimitPercent, decimal GpuLimitPercent, decimal VramLimitPercent,
        int QueueLimit, bool RequireGpu);

    // Percentages refer to used capacity, not free capacity. Null means unknown.
    public sealed record Snapshot(string SourceId, DateTimeOffset ObservedUtc, decimal? CpuPercent,
        decimal? RamPercent, decimal? StoragePercent, decimal? GpuPercent, decimal? VramPercent,
        int? QueuedTasks, int ActiveAgents, int PendingAgents);

    public sealed record Assessment(string SourceId, DateTimeOffset ObservedUtc, string ResourceState,
        IReadOnlyList<string> Reasons, bool GpuEvidenceAvailable, bool DeferNonCriticalWork,
        RacOrganizationCapacityPolicy.Recommendation CapacityRecommendation)
    {
        public bool PreserveCriticalWork => true;
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Assessment Evaluate(Limits limits, Snapshot snapshot,
        RacOrganizationCapacityPolicy.Limits capacityLimits,
        RacOrganizationCapacityPolicy.Snapshot capacitySnapshot, DateTimeOffset now,
        long requestedBudget)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (limits.MaxAge <= TimeSpan.Zero || limits.MaxAge > TimeSpan.FromDays(1) || limits.QueueLimit <= 0
            || new[] { limits.CpuLimitPercent, limits.RamLimitPercent, limits.StorageLimitPercent,
                limits.GpuLimitPercent, limits.VramLimitPercent }.Any(p => p <= 0 || p > 100))
            throw new ArgumentException("Invalid resource limits.", nameof(limits));
        if (string.IsNullOrWhiteSpace(snapshot.SourceId) || snapshot.SourceId.Length > 100
            || snapshot.SourceId != snapshot.SourceId.Trim() || snapshot.SourceId.Any(char.IsControl)
            || new[] { snapshot.CpuPercent, snapshot.RamPercent, snapshot.StoragePercent,
                snapshot.GpuPercent, snapshot.VramPercent }.Any(p => p is < 0 or > 100)
            || snapshot.QueuedTasks is < 0 || snapshot.ActiveAgents < 0 || snapshot.PendingAgents < 0)
            throw new ArgumentException("Invalid resource observation.", nameof(snapshot));

        // Existing capacity policy remains authoritative for budget, cadence and
        // sustained demand. The physical envelope can only reduce its candidates.
        var capacity = RacOrganizationCapacityPolicy.Evaluate(capacityLimits, capacitySnapshot, now, requestedBudget);
        var reasons = new List<string>();
        var incomplete = false;
        void Missing(string reason) { incomplete = true; reasons.Add(reason); }
        void Check(decimal? observed, decimal threshold, string name, bool required)
        {
            if (observed is null)
            {
                if (required) Missing("MISSING_" + name);
            }
            else if (observed >= threshold)
                reasons.Add(name + "_PRESSURE");
        }

        if (snapshot.ObservedUtc > now) Missing("FUTURE_SAMPLE");
        else if (now - snapshot.ObservedUtc > limits.MaxAge) Missing("STALE_SAMPLE");
        if (snapshot.ActiveAgents != capacitySnapshot.ActiveAgents || snapshot.PendingAgents != capacitySnapshot.PendingAgents)
            Missing("AGENT_COUNT_MISMATCH");
        Check(snapshot.CpuPercent, limits.CpuLimitPercent, "CPU", true);
        Check(snapshot.RamPercent, limits.RamLimitPercent, "RAM", true);
        Check(snapshot.StoragePercent, limits.StorageLimitPercent, "STORAGE", true);
        // An explicitly CPU-only workload may omit both GPU metrics. If either is
        // present, require the complete pair; never treat missing VRAM/usage as zero.
        var requireGpuMetrics = limits.RequireGpu || snapshot.GpuPercent.HasValue || snapshot.VramPercent.HasValue;
        Check(snapshot.GpuPercent, limits.GpuLimitPercent, "GPU", requireGpuMetrics);
        Check(snapshot.VramPercent, limits.VramLimitPercent, "VRAM", requireGpuMetrics);
        if (snapshot.QueuedTasks is null) Missing("MISSING_QUEUE");
        else if (snapshot.QueuedTasks >= limits.QueueLimit) reasons.Add("QUEUE_PRESSURE");

        var state = incomplete ? "EVIDENCE_INCOMPLETE" : reasons.Count > 0 ? "PRESSURE" : "HEADROOM";
        var blocked = state != "HEADROOM";
        // Keep existing budget, cooldown and demand denials visible alongside pressure.
        if (blocked && capacity.CandidateCount > 0)
            capacity = new(0, incomplete ? "RESOURCE_EVIDENCE_REQUIRED" : "RESOURCE_PRESSURE", false, false);
        return new(snapshot.SourceId, snapshot.ObservedUtc.ToUniversalTime(), state,
            Array.AsReadOnly(reasons.ToArray()), snapshot.GpuPercent.HasValue && snapshot.VramPercent.HasValue,
            blocked, capacity);
    }
}
