namespace RAC.Application;

// Advisory only: no transfer, activation or financial authorization.
public static class RacOrganizationSuccessionPolicy
{
    public sealed record Result(string Reason, bool EligibleForReview)
    {
        public bool TradingAuthorized => false;
    }

    public static Result Evaluate(string outgoingId, string successorId, bool essential,
        int? pendingTasks, int? openPositions, bool memoryVerified, bool successorHomologated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outgoingId);
        ArgumentException.ThrowIfNullOrWhiteSpace(successorId);
        if (string.Equals(outgoingId.Trim(), successorId.Trim(), StringComparison.OrdinalIgnoreCase))
            return new("DISTINCT_SUCCESSOR_REQUIRED", false);
        var drain = RacOrganizationDrainPolicy.Evaluate(outgoingId, essential, pendingTasks, openPositions);
        if (!drain.EligibleForReview)
            return new(drain.State, false);
        if (!memoryVerified || !successorHomologated)
            return new("CONTINUITY_EVIDENCE_REQUIRED", false);
        return new("INDEPENDENT_SUCCESSION_REVIEW", true);
    }
}
