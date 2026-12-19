using RAC.Api;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacImprovementEvidencePreflightTests
{
    private static RacImprovementTransitionRequestRecord Pending() => new()
    {
        Id = Guid.NewGuid(), ProposalId = "MEL-000001",
        ProposalDigest = new string('A', 64), FromStatus = "TRIAGEM",
        ToStatus = "APROVADA", RequesterId = Guid.NewGuid()
    };

    [Fact]
    public void No_evidence_never_unblocks_governance_or_finances()
    {
        var request = Pending();
        var result = RacImprovementEvidencePreflight.Evaluate(request, [], [],
            request.ProposalDigest, request.FromStatus);
        Assert.Equal("BLOCKED_ADVISORY_ONLY", result.State);
        Assert.False(result.OwnerAuthorizationVerified);
        Assert.False(result.IndependentEvidenceVerified);
        Assert.False(result.StatusTransitionAuthorized);
        Assert.False(result.FinancialAuthorization);
        Assert.False(result.HashMatchOnly);
        Assert.Contains(result.Findings, x => x.Code == "MISSING_OWNER_EVIDENCE");
        Assert.Contains(result.Findings, x => x.Code == "MISSING_INDEPENDENT_EVIDENCE");
    }

    [Fact]
    public void Stale_request_and_orphan_receipt_are_blocked()
    {
        var request = Pending();
        var orphan = new RacImprovementEvidenceIntegrityRecord
        {
            Id = Guid.NewGuid(), AttestationId = Guid.NewGuid(), Result = "HASH_MATCH_ONLY"
        };
        var result = RacImprovementEvidencePreflight.Evaluate(request, [], [orphan],
            new string('B', 64), request.FromStatus);
        Assert.Contains(result.Findings, x => x.Code == "STALE_REQUEST");
        Assert.Contains(result.Findings, x => x.Code == "ORPHAN_HASH_RECEIPT");
        Assert.False(result.StatusTransitionAuthorized);
    }

    [Fact]
    public void Declared_evidence_with_matching_hash_is_still_unverified()
    {
        var request = Pending();
        var administrator = Guid.NewGuid();
        var reviewer = Guid.NewGuid();
        var hash = new string('F', 64);
        var declaration = new RacImprovementTransitionAttestationRecord
        {
            Id = Guid.NewGuid(), TransitionRequestId = request.Id,
            ProposalId = request.ProposalId, ProposalDigest = request.ProposalDigest,
            Kind = "OWNER_EVIDENCE", ActorId = administrator,
            ActorRole = RacRoles.Administrator,
            EvidenceSha256 = hash, VerificationStatus = "DECLARED_UNVERIFIED"
        };
        var receipt = new RacImprovementEvidenceIntegrityRecord
        {
            Id = Guid.NewGuid(), AttestationId = declaration.Id,
            TransitionRequestId = request.Id, ProposalId = request.ProposalId,
            ProposalDigest = request.ProposalDigest, CheckerId = reviewer,
            CheckerRole = RacRoles.RiskReviewer,
            DeclaredSha256 = hash, CalculatedSha256 = hash,
            ByteCount = 128, Result = "HASH_MATCH_ONLY"
        };
        var result = RacImprovementEvidencePreflight.Evaluate(request, [declaration], [receipt],
            request.ProposalDigest, request.FromStatus);
        Assert.True(result.HashMatchOnly);
        Assert.False(result.OwnerAuthorizationVerified);
        Assert.False(result.StatusTransitionAuthorized);
        Assert.False(result.FinancialAuthorization);
        Assert.Contains(result.Findings, x => x.Code == "CUSTODY_UNVERIFIED");
        Assert.Contains(result.Findings, x => x.Code == "SIGNATURE_UNVERIFIED");
    }
}
