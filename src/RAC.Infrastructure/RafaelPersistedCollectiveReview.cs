using RAC.Application;

namespace RAC.Infrastructure;

// Explicit advisory entry point. No execution, scheduling or account writes.
public sealed class RafaelPersistedCollectiveReview(
    RafaelCapitalReader capital,
    CarlosRafaelEvidenceReader reports,
    CarlosFinancialEvidenceService carlos,
    RacAnaRecentReview ana,
    RafaelCarlosAnaResearchReview collective,
    TimeProvider clock)
{
    public async Task<RafaelCarlosAnaResearchResult> ReviewAsync(
        ResearchExperimentPlan.Row stress, string manifestId,
        Guid rafaelTask, Guid samuelTask, Guid miguelTask,
        RafaelAllocationLimits limits, IReadOnlyList<RafaelAgentEvidence> agents,
        TimeSpan maximumAge, CancellationToken ct = default)
    {
        if (maximumAge <= TimeSpan.Zero || maximumAge > TimeSpan.FromDays(1))
            throw new ArgumentException("Invalid evidence window.");
        var now = clock.GetUtcNow();
        var financial = await carlos.ReviewAsync(rafaelTask, samuelTask, miguelTask, now, maximumAge, ct);
        var coordination = await ana.ReviewAsync(now, maximumAge, ct);
        var evidence = await reports.ReadAsync(rafaelTask, now, maximumAge, ct);
        var snapshot = await capital.ReadAsync(ct);
        if (!Matches(snapshot, evidence))
            financial = financial with { Status = financial.Status == "RISK_LOCKED" ? "RISK_LOCKED" : "REVIEW_REQUIRED",
                Reasons = Array.AsReadOnly(financial.Reasons.Append("CAPITAL_EVIDENCE_MISMATCH").ToArray()) };
        return await collective.EvaluateAsync(stress, manifestId, snapshot, limits, agents,
            financial, coordination, now, maximumAge, .01m, ct);
    }

    public static bool Matches(RafaelStoredCapital? capital, IReadOnlyList<CarlosRafaelEvidence> reports)
    {
        if (capital is null || reports.Count != 1 || capital.Snapshot.RiskLocked) return false;
        var report = CarlosRafaelReportReview.Review(reports[0]);
        if (report.Status != "HUMAN_REVIEW_REQUIRED" ||
            report.Capital != RafaelCapitalAnalysis.Evaluate(capital.Snapshot)) return false;
        using var json = System.Text.Json.JsonDocument.Parse(reports[0].Content);
        var root=json.RootElement;
        // The aggregate capital can remain identical while the ledger or cycle changes.
        // Validate all reported fields that can be directly reconciled with the stored snapshot.
        return root.TryGetProperty("UpdatedUtc", out var updated) &&
            updated.ValueKind == System.Text.Json.JsonValueKind.String &&
            updated.TryGetDateTimeOffset(out var timestamp) && timestamp == capital.UpdatedUtc &&
            timestamp <= reports[0].ObservedUtc &&
            root.TryGetProperty("LastCycleUtc", out var cycle) &&
            cycle.ValueKind == System.Text.Json.JsonValueKind.String &&
            cycle.TryGetDateTimeOffset(out var cycleUtc) && cycleUtc == capital.LastCycleUtc &&
            cycleUtc <= reports[0].ObservedUtc &&
            root.TryGetProperty("PositionCount", out var positions) &&
            positions.ValueKind == System.Text.Json.JsonValueKind.Number &&
            positions.TryGetInt32(out var positionCount) && positionCount >= 0 && positionCount == capital.PositionCount &&
            root.TryGetProperty("FillCount", out var fills) &&
            fills.ValueKind == System.Text.Json.JsonValueKind.Number &&
            fills.TryGetInt32(out var fillCount) && fillCount >= 0 && fillCount == capital.FillCount &&
            root.TryGetProperty("RealizedNetProfit", out var realized) &&
            realized.ValueKind == System.Text.Json.JsonValueKind.Number &&
            realized.TryGetDecimal(out var netProfit) && netProfit == capital.RealizedNetProfit;
    }
}
