using RAC.Api;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacImprovementTransitionPolicyTests
{
    private const string Digest = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private static RacImprovementDashboard.Proposal Proposal(string status = "TRIAGEM", string[]? pending = null) =>
        new("MEL-000001", "Melhoria segura", "SOLICITACAO", status, "44.09", "", "",
            "P2", "REVISAR", "REVISAR", "PENDENTE", pending ?? [], true, false);
    private static RacImprovementDecisionRecord Opinion(string role, string decision = "APROVAR",
        Guid? id = null, string digest = Digest) =>
        new()
        {
            Id = Guid.NewGuid(), ProposalId = "MEL-000001", ProposalDigest = digest,
            ReviewerId = id ?? Guid.NewGuid(), ReviewerRole = role, Decision = decision,
            Justification = "Justificativa documentada.", RecordedUtc = DateTimeOffset.UtcNow
        };

    [Theory]
    [InlineData("PROPOSTA", "TRIAGEM")]
    [InlineData("TRIAGEM", "APROVADA,REJEITADA,ADIADA")]
    [InlineData("APROVADA", "PLANEJADA,ADIADA")]
    [InlineData("PLANEJADA", "EM_EXECUCAO,ADIADA")]
    [InlineData("EM_EXECUCAO", "HOMOLOGADA,ADIADA")]
    [InlineData("HOMOLOGADA", "APOSENTADA")]
    [InlineData("REJEITADA", "")]
    [InlineData("ADIADA", "TRIAGEM,APOSENTADA")]
    [InlineData("APOSENTADA", "")]
    public void Describes_only_candidate_edges_and_never_authorizes_status_or_finance(string status, string candidates)
    {
        var readiness = RacImprovementTransitionPolicy.Evaluate(Proposal(status), Digest, []);
        Assert.Equal(candidates, string.Join(",", readiness.CandidateStates));
        Assert.Equal(status, readiness.DocumentaryStatus);
        Assert.False(readiness.StatusTransitionAuthorized);
        Assert.False(readiness.FinancialAuthorization);
        Assert.Contains("AUTORIZACAO_FORMAL_DO_PROPRIETARIO_PENDENTE", readiness.GateCodes);
        Assert.Contains("PERSISTENCIA_AUDITAVEL_DE_TRANSICAO_PENDENTE", readiness.GateCodes);
        if (candidates.Length == 0) Assert.Contains("ESTADO_TERMINAL_SEM_TRANSICAO", readiness.GateCodes);
    }

    [Fact]
    public void Detects_missing_independent_reviews_and_documentary_pending()
    {
        var admin = Opinion(RacRoles.Administrator);
        var wrongDigest = Opinion(RacRoles.RiskReviewer, digest: new string('B', 64));
        var readiness = RacImprovementTransitionPolicy.Evaluate(Proposal(pending: ["VERIFICAR_RISCO"]),
            Digest, [admin, wrongDigest]);
        Assert.Equal(1, readiness.ApprovingAdministrators);
        Assert.Equal(0, readiness.ApprovingRiskReviewers);
        Assert.Equal(1, readiness.DistinctHumanApprovals);
        Assert.Contains("PARECER_RISCO_INDEPENDENTE_AUSENTE", readiness.GateCodes);
        Assert.Contains("PENDENCIAS_DOCUMENTAIS", readiness.GateCodes);
    }

    [Fact]
    public void Two_distinct_human_roles_are_not_execution_authority()
    {
        var votes = new[] { Opinion(RacRoles.Administrator), Opinion(RacRoles.RiskReviewer) };
        var readiness = RacImprovementTransitionPolicy.Evaluate(Proposal(), Digest, votes);
        Assert.Equal(1, readiness.ApprovingAdministrators);
        Assert.Equal(1, readiness.ApprovingRiskReviewers);
        Assert.Equal(2, readiness.DistinctHumanApprovals);
        Assert.DoesNotContain("PARECER_RISCO_INDEPENDENTE_AUSENTE", readiness.GateCodes);
        Assert.False(readiness.StatusTransitionAuthorized);
        Assert.False(readiness.FinancialAuthorization);
    }

    [Fact]
    public void Same_identity_cannot_satisfy_independent_review_and_veto_is_visible()
    {
        var id = Guid.NewGuid();
        var votes = new[] { Opinion(RacRoles.Administrator, id:id),
            Opinion(RacRoles.RiskReviewer, id:id), Opinion(RacRoles.RiskReviewer,"REJEITAR") };
        var readiness = RacImprovementTransitionPolicy.Evaluate(Proposal(), Digest, votes);
        Assert.Equal(0, readiness.ApprovingRiskReviewers);
        Assert.Contains("PARECER_RISCO_INDEPENDENTE_AUSENTE", readiness.GateCodes);
        Assert.Contains("PARECER_CONTRARIO_REGISTRADO", readiness.GateCodes);
        Assert.False(readiness.StatusTransitionAuthorized);
    }

    [Fact]
    public void Rejects_invalid_documentary_state_and_invalid_digest()
    {
        Assert.Throws<ArgumentException>(() => RacImprovementTransitionPolicy.Evaluate(
            Proposal("HABILITAR_TRADING"), Digest, []));
        Assert.Throws<ArgumentException>(() => RacImprovementTransitionPolicy.Evaluate(
            Proposal(), "incorrect", []));
    }
}
