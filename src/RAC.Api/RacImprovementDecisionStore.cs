using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api;

// Internal service only. No route, status transition, or financial authorization.
public sealed class RacImprovementDecisionStore(IDbContextFactory<RacDbContext> factory)
{
    public static string Fingerprint(RacImprovementDashboard.Proposal proposal) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(proposal)));

    public async Task<RacImprovementDecisionRecord> RecordAsync(string repositoryRoot,
        string proposalId, string expectedDigest, string decision, string justification,
        ClaimsPrincipal principal, CancellationToken ct = default)
    {
        // Never use a client-supplied proposal status, reviewer identity or timestamp.
        var proposal = RacImprovementDashboard.Read(repositoryRoot).propostas
            .SingleOrDefault(x => x.id == proposalId)
            ?? throw new InvalidOperationException("Proposta indisponivel.");
        var digest = Fingerprint(proposal);
        if (!string.Equals(digest, expectedDigest, StringComparison.Ordinal))
            throw new InvalidOperationException("Proposta alterada; revise novamente.");
        var review = RacImprovementDecision.Create(proposal.id, proposal.status,
            decision, justification, principal, DateTimeOffset.UtcNow);
        var reviewerId = Guid.Parse(review.ReviewerId);
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == reviewerId, ct);
        if (user is null || !user.Enabled ||
            user.Role is not (RacRoles.Administrator or RacRoles.RiskReviewer) ||
            !principal.IsInRole(user.Role) ||
            user.UserName != principal.Identity?.Name ||
            await db.OrganizationMembers.AnyAsync(x => x.Id == review.ReviewerId, ct))
            throw new UnauthorizedAccessException("Revisor humano autorizado obrigatorio.");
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
