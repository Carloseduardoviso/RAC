namespace RAC.Application;

// Advisory only. Unknown operational evidence blocks deactivation.
public static class RacOrganizationDrainPolicy
{
    public sealed record Decision(string State,bool EligibleForReview,bool TradingAuthorized);
    public static Decision Evaluate(string memberId,bool essential,int? pendingTasks,int? openPositions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        if(pendingTasks is < 0 || openPositions is < 0) throw new ArgumentException("Invalid drain evidence.");
        if(essential || RacOrganization.Leaders.Any(x=>string.Equals(x.Id,memberId.Trim(),StringComparison.OrdinalIgnoreCase)))
            return new("ESSENTIAL_REVIEW_REQUIRED",false,false);
        if(pendingTasks is null || openPositions is null) return new("EVIDENCE_REQUIRED",false,false);
        if(openPositions > 0) return new("OPEN_POSITIONS",false,false);
        if(pendingTasks > 0) return new("DRAIN_REQUIRED",false,false);
        return new("DEACTIVATION_REVIEW",true,false);
    }
}
