namespace RAC.Api.Security;

/// <summary>
/// Advisory preflight for a scoped collective review assignment.
/// Never issues claims, assigns tasks, verifies identity or records approval.
/// </summary>
public static class RacAgentDelegationPreflight
{
    public sealed record Agent(string Id, string Role);
    public sealed record Proposal(string TaskId, string ScopeId, Agent Requester,
        Agent Recipient, Agent RiskReviewer, string Capability, DateTimeOffset ExpiresAt);
    public sealed record Result(string Reason, bool CanSubmitForReview)
    {
        public bool RequiresIndependentReview => true;
        public bool GrantsPermission => false;
        public bool TradingAuthorized => false;
    }

    public static Result Evaluate(Proposal proposal, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        if (!IsIdentifier(proposal.TaskId) || !IsIdentifier(proposal.ScopeId))
            return new("INVALID_SCOPE", false);
        if (proposal.ExpiresAt == DateTimeOffset.MaxValue)
            return new("SCOPE_EXPIRY_REQUIRED", false);
        if (proposal.ExpiresAt <= now)
            return new("EXPIRED", false);
        if (!Known(proposal.Requester) || !Known(proposal.Recipient) || !Known(proposal.RiskReviewer))
            return new("UNKNOWN_IDENTITY", false);
        if (proposal.Requester.Id == proposal.Recipient.Id ||
            proposal.Requester.Id == proposal.RiskReviewer.Id ||
            proposal.Recipient.Id == proposal.RiskReviewer.Id)
            return new("SEPARATION_REQUIRED", false);
        if (!RacAgentCompetencies.Has(proposal.RiskReviewer.Id, proposal.RiskReviewer.Role,
                RacAgentCompetencies.RiskAssessment))
            return new("INDEPENDENT_RISK_REQUIRED", false);
        // This initial scope is collective review only; personal memory, risk,
        // coordination, lifecycle, evidence and all unknown claims are excluded.
        if (proposal.Capability != RacAgentCompetencies.CollectiveReview ||
            !RacAgentCompetencies.Has(proposal.Requester.Id, proposal.Requester.Role, proposal.Capability) ||
            !RacAgentCompetencies.Has(proposal.Recipient.Id, proposal.Recipient.Role, proposal.Capability))
            return new("CAPABILITY_NOT_DELEGABLE", false);
        return new("INDEPENDENT_REVIEW_PENDING", true);
    }

    private static bool Known(Agent? agent) =>
        agent is not null && RacAgentCompetencies.For(agent.Id, agent.Role).Count > 0;

    private static bool IsIdentifier(string? value) =>
        value is { Length: > 0 and <= 80 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
