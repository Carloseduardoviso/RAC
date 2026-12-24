using System.Security.Cryptography;
using RAC.Domain;

namespace RAC.Api;

// 44.09.10: deterministic, advisory-only consistency preflight.
// A hash match is not custody, signer identity, owner authorization or state change.
public static class RacImprovementEvidencePreflight
{
    public sealed record Finding(string Code, string Description);
    public sealed record Result(string State, Finding[] Findings, bool HashMatchOnly,
        bool OwnerAuthorizationVerified, bool IndependentEvidenceVerified,
        bool StatusTransitionAuthorized, bool FinancialAuthorization);

    public static Result Evaluate(
        RacImprovementTransitionRequestRecord request,
        IEnumerable<RacImprovementTransitionAttestationRecord> attestations,
        IEnumerable<RacImprovementEvidenceIntegrityRecord> receipts,
        string currentProposalDigest, string currentStatus)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(attestations);
        ArgumentNullException.ThrowIfNull(receipts);
        var findings = new List<Finding>();
        var declared = attestations.ToArray();
        var matched = receipts.ToArray();
        void Flag(string code, string description) => findings.Add(new Finding(code, description));

        if (request.ProposalDigest != currentProposalDigest ||
            request.FromStatus != currentStatus ||
            !RacImprovementTransitionPolicy.IsCandidate(currentStatus, request.ToStatus))
            Flag("STALE_REQUEST", "Pedido incompatível com a versão ou o estado documental atual.");

        foreach (var kind in new[] { "OWNER_EVIDENCE", "INDEPENDENT_EVIDENCE" })
        {
            var items = declared.Where(x => x.Kind == kind && x.TransitionRequestId == request.Id).ToArray();
            if (items.Length == 0) Flag("MISSING_" + kind, "Declaração documental ausente.");
            if (items.Length > 1) Flag("MULTIPLE_" + kind, "Declarações múltiplas exigem revisão humana.");
        }
        foreach (var item in declared)
        {
            if (item.TransitionRequestId != request.Id ||
                item.ProposalId != request.ProposalId ||
                item.ProposalDigest != request.ProposalDigest ||
                item.VerificationStatus != "DECLARED_UNVERIFIED" ||
                item.Kind is not ("OWNER_EVIDENCE" or "INDEPENDENT_EVIDENCE") ||
                item.ActorRole != (item.Kind == "OWNER_EVIDENCE" ? RacRoles.Administrator : RacRoles.RiskReviewer) ||
                item.ActorId == Guid.Empty)
                Flag("INVALID_DECLARATION", "Declaração incompatível ou não verificável.");
            if (item.ActorId == request.RequesterId && item.Kind == "INDEPENDENT_EVIDENCE")
                Flag("SELF_REVIEW", "Solicitante não pode atuar como revisor independente.");
            var itemReceipts = matched.Where(x => x.AttestationId == item.Id).ToArray();
            if (itemReceipts.Length == 0) Flag("MISSING_HASH_RECEIPT", "Ainda não existe recibo da conferência de hash.");
            if (itemReceipts.Length > 1) Flag("DUPLICATE_HASH_RECEIPT", "Mais de um recibo para a declaração.");
            foreach (var receipt in itemReceipts)
            {
                if (receipt.Result != "HASH_MATCH_ONLY" ||
                    receipt.TransitionRequestId != request.Id ||
                    receipt.ProposalId != request.ProposalId ||
                    receipt.ProposalDigest != request.ProposalDigest ||
                    receipt.CheckerId == item.ActorId ||
                    receipt.CheckerId == request.RequesterId ||
                    receipt.CheckerRole != (item.Kind == "OWNER_EVIDENCE" ? RacRoles.RiskReviewer : RacRoles.Administrator) ||
                    receipt.DeclaredSha256 != item.EvidenceSha256 ||
                    receipt.CalculatedSha256 != item.EvidenceSha256 ||
                    receipt.ByteCount is < 1 or > 1_048_576)
                    Flag("INVALID_HASH_RECEIPT", "Recibo inconsistente ou sem segregação.");
            }
        }
        if (matched.Any(x => declared.All(y => y.Id != x.AttestationId)))
            Flag("ORPHAN_HASH_RECEIPT", "Recibo sem declaração correspondente.");
        if (declared.Where(x => x.Kind == "OWNER_EVIDENCE").Any(owner =>
            declared.Where(x => x.Kind == "INDEPENDENT_EVIDENCE")
                .Any(independent => owner.ActorId == independent.ActorId)))
            Flag("ROLE_CONFLICT", "Declarante e revisor independente não podem ser a mesma pessoa.");

        Flag("CUSTODY_UNVERIFIED", "Custódia e origem do arquivo não foram verificadas.");
        Flag("SIGNATURE_UNVERIFIED", "Assinatura e identidade real do proprietário não foram verificadas.");
        Flag("INDEPENDENT_REVIEW_UNVERIFIED", "Revisão humana formal independente não foi homologada.");
        return new Result("BLOCKED_ADVISORY_ONLY", findings.ToArray(),
            matched.Length > 0 && matched.All(x => x.Result == "HASH_MATCH_ONLY"),
            false, false, false, false);
    }

    // Explicit optional composition for declared, independently supplied scope.
    // The current persisted reader has no authenticated source for those inputs
    // and still uses the original overload. Neither overload grants authority.
    public static Result Evaluate(
        RacImprovementTransitionRequestRecord request,
        IEnumerable<RacImprovementTransitionAttestationRecord> attestations,
        IEnumerable<RacImprovementEvidenceIntegrityRecord> receipts,
        string currentProposalDigest, string currentStatus,
        RacImprovementCiQualityEvidence.Binding? expectedBinding,
        RacImprovementCiQualityEvidence.GitLabReceipt? ci,
        RacImprovementCiQualityEvidence.SonarReceipt? sonar)
    {
        var baseline = Evaluate(request, attestations, receipts, currentProposalDigest, currentStatus);
        var quality = RacImprovementCiQualityEvidence.Inspect(request, expectedBinding, ci, sonar,
            !baseline.Findings.Any(x => x.Code == "STALE_REQUEST"));
        return baseline with { Findings = [.. baseline.Findings, .. quality] };
    }
}
