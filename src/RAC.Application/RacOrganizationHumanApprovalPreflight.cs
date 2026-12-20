namespace RAC.Application;

// Consultation-only policy. None of these declarations authenticates a person or grants
// permission to provision. The future persistence path must verify identities and evidence.
public static class RacOrganizationHumanApprovalPreflight
{
    public sealed record OwnerApproval(
        Guid OwnerId,string ProposalId,string EvidenceId,bool Approved);
    public sealed record Result(bool ReadyForIndependentVerification,
        string Reason,bool RegistrationAuthorized,bool TradingAuthorized);

    public static Result Evaluate(
        RacOrganizationHiringPolicy.Recommendation recommendation,
        OwnerApproval? owner,
        RacOrganizationHiringReview.Review? technical,
        RacOrganizationHiringReview.Review? risk)
    {
        ArgumentNullException.ThrowIfNull(recommendation);
        var review=RacOrganizationHiringReview.Evaluate(recommendation,technical,risk);
        if(!review.EligibleForRegistration)
            return new(false,review.Reason,false,false);
        if(owner is null || owner.OwnerId==Guid.Empty || !owner.Approved ||
            owner.ProposalId!=recommendation.Proposal.Id ||
            !ValidEvidence(owner.EvidenceId))
            return new(false,"OWNER_EVIDENCE_REQUIRED",false,false);
        // Distinct source references are necessary, but do not prove identity or custody.
        if(SameEvidence(owner.EvidenceId,technical!.EvidenceId) ||
           SameEvidence(owner.EvidenceId,risk!.EvidenceId))
            return new(false,"DISTINCT_OWNER_EVIDENCE_REQUIRED",false,false);
        return new(true,"UNVERIFIED_DECLARATIONS_REVIEW_REQUIRED",false,false);
    }

    private static bool ValidEvidence(string? evidence)
        =>!string.IsNullOrWhiteSpace(evidence) && evidence.Length<=128 &&
          !evidence.Any(char.IsControl);
    private static bool SameEvidence(string a,string b)
        =>string.Equals(a.Trim(),b.Trim(),StringComparison.OrdinalIgnoreCase);
}
