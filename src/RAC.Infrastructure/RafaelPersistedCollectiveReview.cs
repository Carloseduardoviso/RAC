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
        return json.RootElement.TryGetProperty("UpdatedUtc", out var updated) &&
            updated.ValueKind == System.Text.Json.JsonValueKind.String &&
            updated.TryGetDateTimeOffset(out var timestamp) && timestamp == capital.UpdatedUtc &&
            timestamp <= reports[0].ObservedUtc;
    }
}
