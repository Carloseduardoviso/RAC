using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api;

// Records human opinions only; never changes proposal status or grants financial authority.
public sealed class RacImprovementDecisionStore(IDbContextFactory<RacDbContext> factory)
{
    public sealed class DocumentsUnavailableException(Exception inner)
        : IOException("Relatorios documentais indisponiveis.", inner);
    public sealed record ReviewPacket(RacImprovementDashboard.Proposal Proposal, string ProposalDigest,
        bool CanSubmitOpinion, bool StatusTransitionAuthorized, bool FinancialAuthorization);
    public sealed record HistoryPage(RacImprovementDecisionRecord[] Decisions, bool Truncated,
        bool StatusTransitionAuthorized, bool FinancialAuthorization);
    public static string Fingerprint(RacImprovementDashboard.Proposal proposal) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(proposal)));

    private static RacImprovementDashboard.Proposal FindProposal(string root, string id)
    {
        RacImprovementDashboard.Snapshot snapshot;
        try { snapshot = RacImprovementDashboard.Read(root); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException
            or ArgumentException or OverflowException)
        { throw new DocumentsUnavailableException(ex); }
        return snapshot.propostas.SingleOrDefault(p => p.id == id)
            ?? throw new KeyNotFoundException("Proposta indisponivel.");
    }

    private static async Task<RacUser> RequireHumanAsync(RacDbContext db, ClaimsPrincipal principal, CancellationToken ct)
    {
        if (principal.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) || id == Guid.Empty)
            throw new UnauthorizedAccessException("Revisor humano autorizado obrigatorio.");
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (user is null || !user.Enabled ||
            user.Role is not (RacRoles.Administrator or RacRoles.RiskReviewer) ||
            !principal.IsInRole(user.Role) ||
            user.UserName != principal.Identity?.Name ||
            await db.OrganizationMembers.AnyAsync(x => x.Id == id.ToString("D"), ct))
            throw new UnauthorizedAccessException("Revisor humano autorizado obrigatorio.");
        return user;
    }

    public async Task<ReviewPacket> ReadReviewAsync(string repositoryRoot, string proposalId,
        ClaimsPrincipal principal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var user = await RequireHumanAsync(db, principal, ct);
        var proposal = FindProposal(repositoryRoot, proposalId);
        var digest = Fingerprint(proposal);
        var canSubmit = proposal.status == "TRIAGEM" &&
            !await db.ImprovementDecisions.AnyAsync(x => x.ProposalId == proposal.id &&
                x.ProposalDigest == digest && x.ReviewerId == user.Id, ct);
        await tx.CommitAsync(ct);
        return new ReviewPacket(proposal, digest, canSubmit, false, false);
    }

    public async Task<RacImprovementTransitionPolicy.ReadinessPacket> ReadTransitionReadinessAsync(
        string repositoryRoot, string proposalId, ClaimsPrincipal principal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireHumanAsync(db, principal, ct);
        var proposal = FindProposal(repositoryRoot, proposalId);
        var digest = Fingerprint(proposal);
        var opinions = await db.ImprovementDecisions.AsNoTracking()
            .Where(x => x.ProposalId == proposal.id && x.ProposalDigest == digest)
            .OrderBy(x => x.Id).Take(10001).ToArrayAsync(ct);
        if (opinions.Length > 10000)
            throw new DocumentsUnavailableException(new InvalidDataException("Pareceres excedem limite de auditoria."));
        var readiness = RacImprovementTransitionPolicy.Evaluate(proposal, digest, opinions);
        await tx.CommitAsync(ct);
        return readiness;
    }

    public async Task<HistoryPage> ReadHistoryAsync(string proposalId, ClaimsPrincipal principal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireHumanAsync(db, principal, ct);
        var rows = await db.ImprovementDecisions.AsNoTracking().Where(x => x.ProposalId == proposalId)
            .OrderByDescending(x => x.RecordedUtc).ThenByDescending(x => x.Id).Take(101).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return new HistoryPage(rows.Take(100).ToArray(), rows.Length > 100, false, false);
    }

    public async Task<RacImprovementDecisionRecord> RecordAsync(string repositoryRoot,
        string proposalId, string expectedDigest, string decision, string justification,
        ClaimsPrincipal principal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var user = await RequireHumanAsync(db, principal, ct);
        // Never use a client-supplied proposal status, reviewer identity or timestamp.
        var proposal = FindProposal(repositoryRoot, proposalId);
        var digest = Fingerprint(proposal);
        if (!string.Equals(digest, expectedDigest, StringComparison.Ordinal))
            throw new InvalidOperationException("Proposta alterada; revise novamente.");
        var review = RacImprovementDecision.Create(proposal.id, proposal.status,
            decision, justification, principal, DateTimeOffset.UtcNow);
        var reviewerId = user.Id;
        if (await db.ImprovementDecisions.AnyAsync(x => x.ProposalId == proposal.id &&
            x.ProposalDigest == digest && x.ReviewerId == reviewerId, ct))
            throw new InvalidOperationException("Parecer ja registrado para esta versao.");
        var entry = new RacImprovementDecisionRecord
        {
            Id = Guid.NewGuid(), ProposalId = proposal.id, ProposalDigest = digest,
            ReviewerId = reviewerId, ReviewerRole = user.Role,
            Decision = review.Decision, Justification = review.Justification,
            RecordedUtc = review.ReviewedUtc
        };
        db.ImprovementDecisions.Add(entry);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return entry;
    }
}
