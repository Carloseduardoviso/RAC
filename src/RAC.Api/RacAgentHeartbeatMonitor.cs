using System.Collections.Concurrent;

namespace RAC.Api;

// Process-local observations. Only a running executor may emit a heartbeat.
// This never changes registry state or authorizes trading.
public sealed class RacAgentHeartbeatMonitor(TimeProvider? timeProvider = null)
{
    public static readonly TimeSpan DefaultStaleAfter = TimeSpan.FromMinutes(3);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private sealed record Entry(DateTimeOffset LastSeenUtc, DateTimeOffset LastStartedUtc,
        string State, long Successes, long Failures, string? LastFailureType, int ActiveExecutions);

    public sealed record Snapshot(string AgentId, string Status, DateTimeOffset? LastSeenUtc,
        DateTimeOffset? LastStartedUtc, long Successes, long Failures,
        string? LastFailureType, bool TradingAuthorized);

    public void ReportStarted(string agentId)
    {
        ValidateAgentId(agentId);
        var now = clock.GetUtcNow();
        entries.AddOrUpdate(agentId,
            _ => new Entry(now, now, "RUNNING", 0, 0, null, 1),
            (_, old) => old with { LastSeenUtc = now, LastStartedUtc = now, State = "RUNNING",
                ActiveExecutions = checked(old.ActiveExecutions + 1) });
    }

    public void ReportSucceeded(string agentId)
    {
        ValidateAgentId(agentId);
        var now = clock.GetUtcNow();
        entries.AddOrUpdate(agentId,
            _ => new Entry(now, now, "IDLE", 1, 0, null, 0),
            (_, old) => old with { LastSeenUtc = now,
                ActiveExecutions = Math.Max(0, old.ActiveExecutions - 1),
                State = old.ActiveExecutions > 1 ? "RUNNING" : "IDLE",
                Successes = old.Successes + 1 });
    }

    public void ReportFailed(string agentId, Exception exception)
    {
        ValidateAgentId(agentId);
        ArgumentNullException.ThrowIfNull(exception);
        var now = clock.GetUtcNow();
        var kind = exception.GetType().Name;
        entries.AddOrUpdate(agentId,
            _ => new Entry(now, now, "FAILED", 0, 1, kind, 0),
            (_, old) => old with { LastSeenUtc = now,
                ActiveExecutions = Math.Max(0, old.ActiveExecutions - 1),
                State = old.ActiveExecutions > 1 ? "RUNNING" : "FAILED",
                Failures = old.Failures + 1, LastFailureType = kind });
    }

    public void ReportCancelled(string agentId)
    {
        ValidateAgentId(agentId);
        var now = clock.GetUtcNow();
        entries.AddOrUpdate(agentId,
            _ => new Entry(now, now, "STOPPED", 0, 0, null, 0),
            (_, old) => old with { LastSeenUtc = now,
                ActiveExecutions = Math.Max(0, old.ActiveExecutions - 1),
                State = old.ActiveExecutions > 1 ? "RUNNING" : "STOPPED" });
    }

    public void ReportStopped(string agentId)
    {
        ValidateAgentId(agentId);
        var now = clock.GetUtcNow();
        entries.AddOrUpdate(agentId,
            _ => new Entry(now, now, "STOPPED", 0, 0, null, 0),
            (_, old) => old with { LastSeenUtc = now, State = "STOPPED",
                ActiveExecutions = 0 });
    }

    public Snapshot Read(string agentId, TimeSpan? staleAfter = null)
    {
        ValidateAgentId(agentId);
        var threshold = staleAfter ?? DefaultStaleAfter;
        if (threshold <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(staleAfter));
        if (!entries.TryGetValue(agentId, out var entry))
            return new(agentId, "NOT_OBSERVED", null, null, 0, 0, null, false);

        var age = clock.GetUtcNow() - entry.LastSeenUtc;
        var status = entry.State is "RUNNING" or "IDLE" && age > threshold
            ? "STALE" : entry.State;
        return new(agentId, status, entry.LastSeenUtc, entry.LastStartedUtc,
            entry.Successes, entry.Failures, entry.LastFailureType, false);
    }

    private static void ValidateAgentId(string agentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        if (agentId.Length > 80 || agentId.Any(c => !(char.IsAsciiLetterLower(c) ||
            char.IsAsciiDigit(c) || c is '-')))
            throw new ArgumentException("Invalid agent identifier.", nameof(agentId));
    }
}
