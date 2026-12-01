using RAC.Application;

namespace RAC.Infrastructure;

// Collective, read-only advisory: never authorizes orders or modifies financial state.
public sealed record RafaelCarlosAnaResearchResult(
    string Status,
    string ResearchStatus,
    string CarlosStatus,
    string AnaStatus,
    string ApprovalDigest,
    IReadOnlyList<RafaelAgentAllocation> Allocations,
    IReadOnlyList<string> Reasons)
{
    public bool TradingAuthorized => false;
}

public sealed class RafaelCarlosAnaResearchReview(RafaelAuditedResearchAllocation research)
{
    public async Task<RafaelCarlosAnaResearchResult> EvaluateAsync(
        ResearchExperimentPlan.Row stress,
        string manifestId,
        RafaelStoredCapital? persistedCapital,
        RafaelAllocationLimits limits,
        IReadOnlyList<RafaelAgentEvidence> agents,
        CarlosFinancialEvidenceResult carlos,
        RacAnaAdvisoryResult ana,
        DateTimeOffset observedUtc,
        TimeSpan maximumAge,
        decimal valuationTolerance,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(carlos);
        ArgumentNullException.ThrowIfNull(ana);
        if (maximumAge <= TimeSpan.Zero || maximumAge > TimeSpan.FromDays(1)
            || valuationTolerance < 0)
            throw new ArgumentException("Invalid collective review window.");

        var financial = CarlosFinancialConsolidation.Evaluate(
            persistedCapital, observedUtc, maximumAge, valuationTolerance);
        var reasons = new List<string>();
        var status = "REVIEW_REQUIRED";
        var researchStatus = "NOT_EVALUATED";
        var digest = string.Empty;
        IReadOnlyList<RafaelAgentAllocation> allocations = Array.AsReadOnly(
            agents.Select(x => new RafaelAgentAllocation(x.AgentId, 0m)).ToArray());

        // A positive review requires persisted, internally consistent PAPER capital and
        // both independent human-review advisories. No caller-supplied boolean can waive this.
        if (financial.Status == "RISK_LOCKED" || carlos.Status == "RISK_LOCKED")
        {
            status = "RISK_LOCKED";
            reasons.Add("RISK_LOCKED");
        }
        else if (financial.Status != "HUMAN_REVIEW_REQUIRED"
                 || carlos.Status != "HUMAN_REVIEW_REQUIRED"
                 || ana.Status != "HUMAN_REVIEW_REQUIRED")
        {
            reasons.Add("FINANCIAL_OR_COORDINATION_REVIEW_INCOMPLETE");
        }
        else if (carlos.EvidenceIds.Count == 0 ||
                 carlos.EvidenceIds.Contains(Guid.Empty) ||
                 carlos.EvidenceIds.Distinct().Count() != carlos.EvidenceIds.Count ||
                 !carlos.EvidenceIds.All(ana.EvidenceIds.Contains))
        {
            reasons.Add("CARLOS_EVIDENCE_NOT_CONFIRMED_BY_ANA");
        }
        else if (agents.Any(x => !x.IndependentValidation))
        {
            reasons.Add("INDEPENDENT_AGENT_VALIDATION_REQUIRED");
        }
        else
        {
            // Only the audited cohort of this exact symbol can yield a research proposal.
            // The downstream allocation still enforces the mapped market agent and risk cap.
            var review = await research.EvaluateAsync(
                stress, manifestId, persistedCapital!.Snapshot, limits, agents, ct);
            researchStatus = review.ResearchStatus;
            digest = review.ApprovalDigest;
            if (researchStatus == "HUMAN_REVIEW_REQUIRED"
                && review.DeteriorationStatus == "NO_ALERT")
            {
                allocations = review.Allocations;
                status = "HUMAN_REVIEW_REQUIRED";
                reasons.Add("ADVISORY_ONLY_HUMAN_REVIEW_REQUIRED");
            }
            else
                reasons.Add("INDEPENDENT_RESEARCH_REVIEW_INCOMPLETE");
        }

        if (status != "HUMAN_REVIEW_REQUIRED")
            allocations = Array.AsReadOnly(
                agents.Select(x => new RafaelAgentAllocation(x.AgentId, 0m)).ToArray());

        return new(status, researchStatus, carlos.Status, ana.Status, digest,
            allocations, Array.AsReadOnly(reasons.Distinct(StringComparer.Ordinal).ToArray()));
    }
}
