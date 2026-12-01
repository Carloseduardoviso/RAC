using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Advisory bridge only: audited independent research is not a trading or capital authorization.
public sealed class RafaelAuditedResearchAllocation(
    IDbContextFactory<RacDbContext> factory,
    IndependentResearchFreezeStore freezes,
    TimeProvider clock)
{
    public sealed record Result(
        string ResearchStatus,
        string DeteriorationStatus,
        string ApprovalDigest,
        IReadOnlyList<RafaelAgentAllocation> Allocations)
    {
        public bool TradingAuthorized => false;
    }

    public async Task<Result> EvaluateAsync(
        ResearchExperimentPlan.Row stress,
        string manifestId,
        RafaelCapitalSnapshot snapshot,
        RafaelAllocationLimits limits,
        IReadOnlyList<RafaelAgentEvidence> agents,
        CancellationToken ct = default)
    {
        // Validate financial inputs even if research is incomplete. Never bypass risk checks.
        RafaelAllocationCapacity.Evaluate(snapshot, limits);
        if (agents is null) throw new ArgumentNullException(nameof(agents));

        // A real SQL-backed audit is mandatory. Exceptions fail closed; no synthetic evidence accepted.
        var review = await new IndependentResearchReviewReader(factory, freezes, clock)
            .ReadAsync(stress, manifestId, ct);

        var eligible = review.Classification.Status == "HUMAN_REVIEW_REQUIRED"
            && review.Deterioration.Status == "NO_ALERT"
            && review.Recommendations.Actions.Contains("REQUEST_ANA_HUMAN_REVIEW", StringComparer.Ordinal)
            && !snapshot.RiskLocked;

        // Even an eligible research review only validates the cohort. It must never
        // manufacture per-agent independent validation or quality scores.
        // IndependentValidation is an explicit, separately verified agent input.
        var guarded = agents.Select(a => a with
        {
            IndependentValidation = eligible && a.IndependentValidation && RacOrganization.InitialTradingAgents.Any(agent => agent.Id == a.AgentId && agent.Name + "USDT" == stress.Symbol)
        }).ToArray();
        var allocations = RafaelCapitalDistribution.Evaluate(snapshot, limits, guarded);
        return new Result(review.Classification.Status, review.Deterioration.Status,
            review.ApprovalDigest, allocations);
    }
}
