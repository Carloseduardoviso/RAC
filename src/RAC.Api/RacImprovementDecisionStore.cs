using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api;

// Records human governance opinions, requests and unverified evidence declarations only.
// Never changes documentary status or grants financial authority.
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

    public sealed record TransitionRequestsPage(RacImprovementTransitionRequestRecord[] Requests,
        bool Truncated, bool StatusTransitionAuthorized, bool FinancialAuthorization);

    public async Task<TransitionRequestsPage> ReadTransitionRequestsAsync(string proposalId,
        ClaimsPrincipal principal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireHumanAsync(db, principal, ct);
        var rows = await db.ImprovementTransitionRequests.AsNoTracking()
            .Where(x => x.ProposalId == proposalId)
            .OrderByDescending(x => x.RequestedUtc).ThenByDescending(x => x.Id)
            .Take(101).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return new TransitionRequestsPage(rows.Take(100).ToArray(), rows.Length > 100, false, false);
    }

    // A request is an audit record, never an authorized or applied transition.
    public async Task<RacImprovementTransitionRequestRecord> RequestTransitionAsync(
        string repositoryRoot, string proposalId, string expectedDigest, string toStatus,
        string justification, ClaimsPrincipal principal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var requester = await RequireHumanAsync(db, principal, ct);
        var proposal = FindProposal(repositoryRoot, proposalId);
        var digest = Fingerprint(proposal);
        if (!string.Equals(expectedDigest, digest, StringComparison.Ordinal))
            throw new InvalidOperationException("Proposta alterada; atualize a consulta.");
        if (!RacImprovementTransitionPolicy.IsCandidate(proposal.status, toStatus))
            throw new ArgumentException("Transicao candidata invalida.", nameof(toStatus));
        var reason = justification?.Trim() ?? "";
        if (reason.Length is < 20 or > 2000)
            throw new ArgumentException("Justificativa invalida.", nameof(justification));
        if (await db.ImprovementTransitionRequests.AnyAsync(x =>
            x.ProposalId == proposal.id && x.ProposalDigest == digest &&
            x.ToStatus == toStatus && x.RequesterId == requester.Id, ct))
            throw new InvalidOperationException("Solicitacao ja registrada para esta versao.");
        var entry = new RacImprovementTransitionRequestRecord
        {
            Id = Guid.NewGuid(), ProposalId = proposal.id, ProposalDigest = digest,
            FromStatus = proposal.status, ToStatus = toStatus, RequesterId = requester.Id,
            RequesterRole = requester.Role, Justification = reason,
            RequestedUtc = DateTimeOffset.UtcNow
        };
        db.ImprovementTransitionRequests.Add(entry);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return entry;
    }

    public sealed record AttestationPage(
        RacImprovementTransitionAttestationRecord[] Attestations, bool Truncated,
        bool OwnerAuthorizationVerified, bool IndependentEvidenceVerified,
        bool StatusTransitionAuthorized, bool FinancialAuthorization);

    public async Task<AttestationPage> ReadAttestationsAsync(string proposalId,
        ClaimsPrincipal principal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireHumanAsync(db, principal, ct);
        var records = await db.ImprovementTransitionAttestations.AsNoTracking()
            .Where(x => x.ProposalId == proposalId)
            .OrderByDescending(x => x.RecordedUtc).ThenByDescending(x => x.Id)
            .Take(101).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return new AttestationPage(records.Take(100).ToArray(), records.Length > 100,
            false, false, false, false);
    }

    // Both source documents and claimed ownership remain UNVERIFIED.
    // Even two distinct human records cannot authorize a transition.
    public async Task<RacImprovementTransitionAttestationRecord> RecordAttestationAsync(
        string repositoryRoot, string proposalId, Guid transitionRequestId, string kind,
        string evidenceReference, string evidenceSha256, string justification,
        ClaimsPrincipal principal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var user = await RequireHumanAsync(db, principal, ct);
        if (transitionRequestId == Guid.Empty ||
            kind is not ("OWNER_EVIDENCE" or "INDEPENDENT_EVIDENCE") ||
            !System.Text.RegularExpressions.Regex.IsMatch(evidenceSha256 ?? "", @"\A[A-F0-9]{64}\z") ||
            evidenceReference is null || evidenceReference.Trim().Length is < 5 or > 240 ||
            evidenceReference.Any(char.IsControl) ||
            justification is null || justification.Trim().Length is < 20 or > 2000)
            throw new ArgumentException("Declaracao invalida.");
        if (kind == "OWNER_EVIDENCE" && user.Role != RacRoles.Administrator)
            throw new UnauthorizedAccessException("Declaracao requer administrador.");
        if (kind == "INDEPENDENT_EVIDENCE" && user.Role != RacRoles.RiskReviewer)
            throw new UnauthorizedAccessException("Revisao requer perfil de risco.");
        var pending = await db.ImprovementTransitionRequests.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == transitionRequestId && x.ProposalId == proposalId, ct)
            ?? throw new KeyNotFoundException("Solicitacao indisponivel.");
        var proposal = FindProposal(repositoryRoot, proposalId);
        if (pending.ProposalDigest != Fingerprint(proposal) ||
            pending.FromStatus != proposal.status ||
            !RacImprovementTransitionPolicy.IsCandidate(proposal.status, pending.ToStatus))
            throw new InvalidOperationException("Solicitacao desatualizada.");
        if (kind == "INDEPENDENT_EVIDENCE" &&
            (user.Id == pending.RequesterId ||
             await db.ImprovementTransitionAttestations.AnyAsync(x =>
                 x.TransitionRequestId == pending.Id && x.Kind == "OWNER_EVIDENCE" &&
                 x.ActorId == user.Id, ct)))
            throw new UnauthorizedAccessException("Revisao nao independente.");
        if (kind == "OWNER_EVIDENCE" &&
            await db.ImprovementTransitionAttestations.AnyAsync(x =>
                x.TransitionRequestId == pending.Id && x.Kind == "INDEPENDENT_EVIDENCE" &&
                x.ActorId == user.Id, ct))
            throw new UnauthorizedAccessException("Declaracao e revisao devem ser independentes.");
        if (await db.ImprovementTransitionAttestations.AnyAsync(x =>
            x.TransitionRequestId == pending.Id && x.Kind == kind && x.ActorId == user.Id, ct))
            throw new InvalidOperationException("Declaracao ja registrada.");
        var record = new RacImprovementTransitionAttestationRecord
        {
            Id = Guid.NewGuid(), TransitionRequestId = pending.Id,
            ProposalId = proposalId, ProposalDigest = pending.ProposalDigest,
            Kind = kind, ActorId = user.Id, ActorRole = user.Role,
            EvidenceReference = evidenceReference.Trim(), EvidenceSha256 = evidenceSha256!,
            Justification = justification.Trim(), VerificationStatus = "DECLARED_UNVERIFIED",
            RecordedUtc = DateTimeOffset.UtcNow
        };
        db.ImprovementTransitionAttestations.Add(record);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return record;
    }

    // Advisory-only evidence preflight; never applies a status transition.
    public async Task<RacImprovementEvidencePreflight.Result> ReadEvidencePreflightAsync(
        string repositoryRoot, string proposalId, Guid transitionRequestId,
        ClaimsPrincipal principal, CancellationToken ct = default)
    {
        if (transitionRequestId == Guid.Empty)
            throw new ArgumentException("Solicitacao invalida.", nameof(transitionRequestId));
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireHumanAsync(db, principal, ct);
        var pending = await db.ImprovementTransitionRequests.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == transitionRequestId && x.ProposalId == proposalId, ct)
            ?? throw new KeyNotFoundException("Solicitacao indisponivel.");
        var proposal = FindProposal(repositoryRoot, proposalId);
        var attestations = await db.ImprovementTransitionAttestations.AsNoTracking()
            .Where(x => x.TransitionRequestId == transitionRequestId)
            .Take(1001).ToArrayAsync(ct);
        var receipts = await db.ImprovementEvidenceIntegrity.AsNoTracking()
            .Where(x => x.TransitionRequestId == transitionRequestId)
            .Take(1001).ToArrayAsync(ct);
        if (attestations.Length > 1000 || receipts.Length > 1000)
            throw new DocumentsUnavailableException(new InvalidDataException("Limite da auditoria excedido."));
        var result = RacImprovementEvidencePreflight.Evaluate(pending, attestations,
            receipts, Fingerprint(proposal), proposal.status);
        await tx.CommitAsync(ct);
        return result;
    }

    public sealed class EvidenceDigestMismatchException : Exception { }
    public sealed record IntegrityPage(RacImprovementEvidenceIntegrityRecord[] Checks,
        bool Truncated, bool OwnerAuthorizationVerified, bool IndependentEvidenceVerified,
        bool StatusTransitionAuthorized, bool FinancialAuthorization);

    public async Task<IntegrityPage> ReadEvidenceIntegrityAsync(string proposalId,
        ClaimsPrincipal principal, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireHumanAsync(db, principal, ct);
        var entries = await db.ImprovementEvidenceIntegrity.AsNoTracking()
            .Where(x => x.ProposalId == proposalId)
            .OrderByDescending(x => x.CheckedUtc).ThenByDescending(x => x.Id)
            .Take(101).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return new IntegrityPage(entries.Take(100).ToArray(), entries.Length > 100,
            false, false, false, false);
    }

    // Only proves that bytes presented to this request hash to the declared digest.
    // No file bytes are stored; no signature, custody, authorisation or ownership is verified.
    public async Task<RacImprovementEvidenceIntegrityRecord> CheckEvidenceIntegrityAsync(
        string repositoryRoot, string proposalId, Guid attestationId,
        byte[] bytes, ClaimsPrincipal principal, CancellationToken ct = default)
    {
        if (attestationId == Guid.Empty || bytes is null || bytes.Length is < 1 or > 1_048_576)
            throw new ArgumentException("Arquivo invalido ou fora do limite.");
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var checker = await RequireHumanAsync(db, principal, ct);
        var attestation = await db.ImprovementTransitionAttestations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == attestationId && x.ProposalId == proposalId, ct)
            ?? throw new KeyNotFoundException("Declaracao indisponivel.");
        if (attestation.VerificationStatus != "DECLARED_UNVERIFIED" ||
            attestation.Kind is not ("OWNER_EVIDENCE" or "INDEPENDENT_EVIDENCE") ||
            attestation.ActorRole != (attestation.Kind == "OWNER_EVIDENCE" ?
                RacRoles.Administrator : RacRoles.RiskReviewer))
            throw new InvalidOperationException("Declaracao inconsistente.");
        var expectedRole = attestation.Kind == "OWNER_EVIDENCE" ?
            RacRoles.RiskReviewer : RacRoles.Administrator;
        if (checker.Role != expectedRole || checker.Id == attestation.ActorId)
            throw new UnauthorizedAccessException("Conferencia independente obrigatoria.");
        var pending = await db.ImprovementTransitionRequests.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == attestation.TransitionRequestId &&
                x.ProposalId == proposalId, ct)
            ?? throw new KeyNotFoundException("Solicitacao indisponivel.");
        if (checker.Id == pending.RequesterId)
            throw new UnauthorizedAccessException("Solicitante nao pode conferir o proprio pedido.");
        var proposal = FindProposal(repositoryRoot, proposalId);
        var digest = Fingerprint(proposal);
        if (pending.ProposalDigest != digest || attestation.ProposalDigest != digest ||
            pending.FromStatus != proposal.status ||
            !RacImprovementTransitionPolicy.IsCandidate(proposal.status, pending.ToStatus))
            throw new InvalidOperationException("Declaracao documental desatualizada.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(attestation.EvidenceSha256,
            @"\A[0-9A-F]{64}\z"))
            throw new InvalidOperationException("Digest declarado invalido.");
        var calculated = Convert.ToHexString(SHA256.HashData(bytes));
        if (!string.Equals(attestation.EvidenceSha256, calculated, StringComparison.Ordinal))
            throw new EvidenceDigestMismatchException();
        if (await db.ImprovementEvidenceIntegrity.AnyAsync(x => x.AttestationId == attestationId, ct))
            throw new InvalidOperationException("Integridade ja conferida para esta declaracao.");
        var result = new RacImprovementEvidenceIntegrityRecord
        {
            Id = Guid.NewGuid(), AttestationId = attestation.Id,
            TransitionRequestId = pending.Id, ProposalId = proposalId,
            ProposalDigest = digest, CheckerId = checker.Id, CheckerRole = checker.Role,
            DeclaredSha256 = attestation.EvidenceSha256, CalculatedSha256 = calculated,
            ByteCount = bytes.Length, Result = "HASH_MATCH_ONLY",
            CheckedUtc = DateTimeOffset.UtcNow
        };
        db.ImprovementEvidenceIntegrity.Add(result);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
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
