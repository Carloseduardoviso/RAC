namespace RAC.Application;

// Pure review gate; evidence must be authenticated by the future persistence workflow.
public static class RacOrganizationHiringReview
{
    public sealed record Review(string ReviewerId,string ProposalId,string EvidenceId,bool Approved);
    public sealed record Decision(bool EligibleForRegistration,string Reason,bool TradingAuthorized);

    public static Decision Evaluate(RacOrganizationHiringPolicy.Recommendation recommendation,
        Review? technical,Review? risk)
    {
        ArgumentNullException.ThrowIfNull(recommendation);
        var p=recommendation.Proposal;
        if(p is null) return new(false,"INVALID_RECOMMENDATION",false);
        RacOrganizationFactory.Proposal expected;
        try { expected=RacOrganizationFactory.Create(p.Id,p.Name,p.Role,p.Asset); }
        catch (ArgumentException) { return new(false,"INVALID_RECOMMENDATION",false); }
        if(p!=expected || !recommendation.RequiresResearchReview || !recommendation.RequiresRiskReview ||
            recommendation.Reason!="CAPACITY_GAP")
            return new(false,"INVALID_RECOMMENDATION",false);
        if(!Valid(technical,"rebeca",p.Id) || !Valid(risk,"carlos",p.Id))
            return new(false,"REVIEW_EVIDENCE_REQUIRED",false);
        if(string.Equals(technical!.EvidenceId.Trim(), risk!.EvidenceId.Trim(), StringComparison.OrdinalIgnoreCase))
            return new(false,"DISTINCT_REVIEW_EVIDENCE_REQUIRED",false);
        if(!technical.Approved || !risk.Approved)
            return new(false,"REVIEW_REJECTED",false);
        return new(true,"ELIGIBLE_FOR_PENDING_HOMOLOGATION",false);
    }

    private static bool Valid(Review? review,string reviewer,string proposalId)
        =>review is not null && review.ReviewerId==reviewer && review.ProposalId==proposalId &&
            !string.IsNullOrWhiteSpace(review.EvidenceId) && review.EvidenceId.Length<=128 &&
            !review.EvidenceId.Any(char.IsControl);
}