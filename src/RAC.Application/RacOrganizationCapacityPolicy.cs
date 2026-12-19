namespace RAC.Application;

/// <summary>Advisory compute capacity policy. No reservation, hiring or budget increase is executed.</summary>
public static class RacOrganizationCapacityPolicy
{
    public sealed record Limits(long ApprovedUnits, int MaxAgents, TimeSpan MinimumInterval, int RequiredConsecutiveGaps);
    // Gross deficit before pending hires; used units include their reserved compute.
    public sealed record Snapshot(long UsedAndReservedUnits, long UnitsPerAgent, int ActiveAgents, int PendingAgents,
        int GrossMissingAgents, int ConsecutiveGaps, DateTimeOffset? LastChange);
    public sealed record Recommendation(int CandidateCount, string Reason, bool OwnerApprovalRequired, bool TradingAuthorized);

    public static Recommendation Evaluate(Limits limits, Snapshot snapshot, DateTimeOffset now, long requestedBudget)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (limits.ApprovedUnits < 0 || limits.MaxAgents < 0 || limits.MinimumInterval <= TimeSpan.Zero ||
            limits.RequiredConsecutiveGaps < 2 || requestedBudget < 0 || snapshot.UsedAndReservedUnits < 0 ||
            snapshot.UnitsPerAgent <= 0 || snapshot.ActiveAgents < 0 || snapshot.PendingAgents < 0 ||
            snapshot.GrossMissingAgents < 0 || snapshot.ConsecutiveGaps < 0 || snapshot.LastChange > now)
            throw new ArgumentException("Invalid compute capacity evidence.");
        if (requestedBudget > limits.ApprovedUnits)
            return new(0, "BUDGET_INCREASE_REQUIRES_OWNER", true, false);
        if (snapshot.LastChange is { } last && now - last < limits.MinimumInterval)
            return new(0, "COOLDOWN", false, false);
        if (snapshot.ConsecutiveGaps < limits.RequiredConsecutiveGaps)
            return new(0, "DEMAND_NOT_SUSTAINED", false, false);
        var slots = Math.Max(0L, (long)limits.MaxAgents - snapshot.ActiveAgents - snapshot.PendingAgents);
        var budgetSlots = Math.Max(0L, requestedBudget - snapshot.UsedAndReservedUnits) / snapshot.UnitsPerAgent;
        var needed = Math.Max(0L, (long)snapshot.GrossMissingAgents - snapshot.PendingAgents);
        var count = (int)Math.Min(needed, Math.Min(slots, budgetSlots));
        return new(count, count == 0 ? "NO_AVAILABLE_CAPACITY" : "CAPACITY_REVIEW", false, false);
    }
}
