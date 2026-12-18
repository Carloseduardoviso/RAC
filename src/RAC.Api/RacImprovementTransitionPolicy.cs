using RAC.Domain;

namespace RAC.Api;

// Advisory state-machine preflight. It never changes status or grants execution rights.
public static class RacImprovementTransitionPolicy
{
    private static readonly IReadOnlyDictionary<string, string[]> CandidateEdges =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["PROPOSTA"] = ["TRIAGEM"],
            ["TRIAGEM"] = ["APROVADA", "REJEITADA", "ADIADA"],
            ["APROVADA"] = ["PLANEJADA", "ADIADA"],
            ["PLANEJADA"] = ["EM_EXECUCAO", "ADIADA"],
            ["EM_EXECUCAO"] = ["HOMOLOGADA", "ADIADA"],
            ["HOMOLOGADA"] = ["APOSENTADA"],
            ["REJEITADA"] = [],
            ["ADIADA"] = ["TRIAGEM", "APOSENTADA"],
            ["APOSENTADA"] = []
        };

    public static bool IsCandidate(string fromStatus, string toStatus) =>
        CandidateEdges.TryGetValue(fromStatus, out var next) && next.Contains(toStatus, StringComparer.Ordinal);

    public sealed record ReadinessPacket(
        string ProposalId, string ProposalDigest, string DocumentaryStatus,
        string[] CandidateStates, string[] GateCodes,
        int ApprovingAdministrators, int ApprovingRiskReviewers,
        int RejectingOpinions, int DistinctHumanApprovals,
        bool StatusTransitionAuthorized, bool FinancialAuthorization);

    public static ReadinessPacket Evaluate(
        RacImprovementDashboard.Proposal proposal, string digest,
        IEnumerable<RacImprovementDecisionRecord> opinions)
    {
        if (!CandidateEdges.TryGetValue(proposal.status, out var next) ||
            !System.Text.RegularExpressions.Regex.IsMatch(proposal.id, @"\AMEL-[0-9]{6}\z") ||
            !System.Text.RegularExpressions.Regex.IsMatch(digest, @"\A[0-9A-F]{64}\z"))
            throw new ArgumentException("Invalid documentary proposal.");

        var current = opinions.Where(o => o.ProposalId == proposal.id && o.ProposalDigest == digest).ToArray();
        var approvals = current.Where(o => o.Decision == "APROVAR").ToArray();
        var admin = approvals.Where(o => o.ReviewerRole == RacRoles.Administrator)
            .Select(o => o.ReviewerId).Where(id => id != Guid.Empty).Distinct().ToArray();
        var risk = approvals.Where(o => o.ReviewerRole == RacRoles.RiskReviewer)
            .Select(o => o.ReviewerId).Where(id => id != Guid.Empty).Distinct().ToArray();
        var independentRisk = risk.Where(id => !admin.Contains(id)).ToArray();
        var rejects = current.Count(o => o.Decision == "REJEITAR");
        var gates = new List<string>();
        if (next.Length == 0) gates.Add("ESTADO_TERMINAL_SEM_TRANSICAO");
        if (proposal.pendencias is null || proposal.pendencias.Length > 0)
            gates.Add("PENDENCIAS_DOCUMENTAIS");
        if (proposal.status != "PROPOSTA")
        {
            if (admin.Length == 0) gates.Add("PARECER_ADMINISTRADOR_AUSENTE");
            if (independentRisk.Length == 0) gates.Add("PARECER_RISCO_INDEPENDENTE_AUSENTE");
            if (rejects > 0) gates.Add("PARECER_CONTRARIO_REGISTRADO");
        }
        if (current.Any(o => o.ReviewerId == Guid.Empty ||
            o.ReviewerRole is not (RacRoles.Administrator or RacRoles.RiskReviewer) ||
            o.Decision is not ("APROVAR" or "REJEITAR")))
            gates.Add("REGISTRO_DE_PARECER_INCONSISTENTE");
        // No owner sign-off, independent evidence attestation or atomic transition ledger exists.
        // Consequently, even a successful advisory preflight MUST remain unauthorized.
        gates.Add("AUTORIZACAO_FORMAL_DO_PROPRIETARIO_PENDENTE");
        gates.Add("REVISAO_INDEPENDENTE_DE_EVIDENCIAS_PENDENTE");
        gates.Add("PERSISTENCIA_AUDITAVEL_DE_TRANSICAO_PENDENTE");
        return new ReadinessPacket(proposal.id, digest, proposal.status, next.ToArray(),
            gates.ToArray(), admin.Length, independentRisk.Length, rejects,
            approvals.Select(o => o.ReviewerId).Where(id => id != Guid.Empty).Distinct().Count(),
            false, false);
    }
}
