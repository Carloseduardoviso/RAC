using System.Security.Claims;
using System.Text.RegularExpressions;
using RAC.Domain;

namespace RAC.Api;

// Domain validation only. No persistence, endpoint or financial authorization.
public static class RacImprovementDecision
{
    public sealed record Review(string ProposalId, string Decision, string Justification,
        string ReviewerId, DateTimeOffset ReviewedUtc, bool FinancialAuthorization);

    public static Review Create(string proposalId, string currentStatus, string decision,
        string justification, ClaimsPrincipal reviewer, DateTimeOffset now)
    {
        var reviewerId = reviewer.FindFirstValue(ClaimTypes.NameIdentifier);
        if (reviewer.Identity?.IsAuthenticated != true ||
            (!reviewer.IsInRole(RacRoles.Administrator) && !reviewer.IsInRole(RacRoles.RiskReviewer)) ||
            !Guid.TryParse(reviewerId, out var id) || id == Guid.Empty)
            throw new UnauthorizedAccessException("Revisor humano autorizado obrigatorio.");
        if (!Regex.IsMatch(proposalId ?? "", @"\AMEL-[0-9]{6}\z"))
            throw new ArgumentException("Identificador invalido.", nameof(proposalId));
        if (currentStatus != "TRIAGEM")
            throw new InvalidOperationException("Somente propostas em triagem podem receber parecer.");
        if (decision is not ("APROVAR" or "REJEITAR"))
            throw new ArgumentException("Decisao invalida.", nameof(decision));
        var reason = justification?.Trim() ?? "";
        if (reason.Length is < 20 or > 2000)
            throw new ArgumentException("Justificativa deve ter entre 20 e 2000 caracteres.", nameof(justification));
        return new Review(proposalId!, decision, reason, id.ToString("D"), now.ToUniversalTime(), false);
    }
}
