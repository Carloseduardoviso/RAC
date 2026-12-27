using static RAC.Api.Security.RacAgentDelegationPreflight;

namespace RAC.Api.Security;

/// <summary>
/// Isolated, in-memory rehearsal of the owner-approved segregation rule.
/// Inputs are synthetic declarations, not authenticated credentials or verified
/// evidence. This type is deliberately not registered in DI, an endpoint, a
/// task executor, or a durable permission store.
/// </summary>
public sealed class RacIsolatedDelegationRehearsal
{
    public sealed record RoleProof(string Id, string Role, Guid CredentialId, DateTimeOffset LeaseExpiresAt);
    public sealed record TaskProof(Proposal Proposal, string ArtifactDigest, RoleProof Requester,
        RoleProof TechnicalReviewer, RoleProof RiskReviewer, RoleProof Owner);
    public sealed record Command(Guid EventId, long ExpectedVersion, string Action, RoleProof Actor,
        TaskProof Proof);
    public sealed record AuditEntry(Guid EventId, long Version, string Action, string ActorId,
        string ActorRole, Guid CredentialId, string TaskId, string ScopeId, string ArtifactDigest,
        DateTimeOffset OccurredAt);
    public sealed record Outcome(string Code, string State, long Version, bool Accepted,
        bool Replay, bool CanRehearse, IReadOnlyList<AuditEntry> Audit)
    {
        public bool IdentityVerified => false;
        public bool GrantsPermission => false;
        public bool TradingAuthorized => false;
    }

    private readonly object gate = new();
    private readonly List<AuditEntry> audit = [];
    private readonly Dictionary<Guid, Command> accepted = [];
    private TaskProof? frozenProof;
    private DateTimeOffset? lastObservedAt;
    private string state = "EMPTY";
    private long Version => audit.Count;

    public Outcome Apply(Command? command, DateTimeOffset now)
    {
        lock (gate)
        {
            if (ClockFailure(now) is string clockFailure)
                return Result(clockFailure);
            if (command is null || command.EventId == Guid.Empty)
                return Result("INVALID_EVENT");
            // Event identity is immutable. Exact replay reflects the current
            // snapshot, never a former eligible state or a fresh approval.
            if (accepted.TryGetValue(command.EventId, out var previous))
                return previous == command
                    ? Result("REPLAY_NO_MUTATION", replay: true)
                    : Result("EVENT_CONFLICT");
            if (command.ExpectedVersion != Version)
                return Result("VERSION_MISMATCH");
            if (ProofFailure(command.Proof, now) is string proofFailure)
                return Result(proofFailure);
            if (frozenProof is not null && frozenProof != command.Proof)
                return Result("PROOF_MISMATCH");

            RoleProof? requiredActor = command.Action switch
            {
                "PROPOSE" => command.Proof.Requester,
                "TECHNICAL_APPROVE" => command.Proof.TechnicalReviewer,
                "RISK_APPROVE" or "RISK_VETO" => command.Proof.RiskReviewer,
                "OWNER_APPROVE" or "REVOKE" => command.Proof.Owner,
                _ => null
            };
            if (requiredActor is null)
                return Result("INVALID_ACTION");
            if (command.Actor != requiredActor)
                return Result("ACTOR_MISMATCH");

            string? next = (state, command.Action) switch
            {
                ("EMPTY", "PROPOSE") => "PROPOSED",
                ("PROPOSED", "TECHNICAL_APPROVE") => "TECHNICALLY_APPROVED",
                ("TECHNICALLY_APPROVED", "RISK_APPROVE") => "RISK_CLEARED",
                ("RISK_CLEARED", "OWNER_APPROVE") => "OWNER_APPROVED",
                ("PROPOSED" or "TECHNICALLY_APPROVED" or "RISK_CLEARED" or "OWNER_APPROVED", "RISK_VETO")
                    => "VETOED",
                ("PROPOSED" or "TECHNICALLY_APPROVED" or "RISK_CLEARED" or "OWNER_APPROVED", "REVOKE")
                    => "REVOKED",
                _ => null
            };
            if (next is null)
                return Result("INVALID_TRANSITION");

            // All state changes, the CAS version and the append-only audit
            // occur under the same gate. There are at most five accepted events
            // in one rehearsal; a terminal veto/revocation cannot be reopened.
            frozenProof ??= command.Proof;
            var entry = new AuditEntry(command.EventId, Version + 1, command.Action, requiredActor.Id,
                requiredActor.Role, requiredActor.CredentialId, command.Proof.Proposal.TaskId,
                command.Proof.Proposal.ScopeId, command.Proof.ArtifactDigest, now);
            audit.Add(entry);
            accepted.Add(command.EventId, command);
            state = next;
            return Result("ACCEPTED", hasAccepted: true);
        }
    }

    /// <summary>Returns permission only to rehearse this exact synthetic snapshot.</summary>
    public Outcome Inspect(TaskProof? proof, DateTimeOffset now)
    {
        lock (gate)
        {
            if (ClockFailure(now) is string clockFailure)
                return Result(clockFailure);
            if (ProofFailure(proof, now) is string proofFailure)
                return Result(proofFailure);
            if (frozenProof is null || state != "OWNER_APPROVED")
                return Result("NOT_ELIGIBLE");
            if (frozenProof != proof)
                return Result("PROOF_MISMATCH");
            return Result("REHEARSAL_ELIGIBLE", hasAccepted: true, canRehearse: true);
        }
    }

    private Outcome Result(string code, bool hasAccepted = false, bool replay = false, bool canRehearse = false) =>
        new(code, state, Version, hasAccepted, replay, canRehearse, Array.AsReadOnly(audit.ToArray()));

    private string? ClockFailure(DateTimeOffset now)
    {
        if (now.Offset != TimeSpan.Zero || now == DateTimeOffset.MinValue || now == DateTimeOffset.MaxValue)
            return "INVALID_CLOCK";
        if (lastObservedAt is not null && now < lastObservedAt.Value)
            return "CLOCK_ROLLBACK";
        lastObservedAt = now;
        return null;
    }

    private static string? ProofFailure(TaskProof? proof, DateTimeOffset now)
    {
        if (proof?.Proposal is not { } proposal ||
            !CanonicalGuid(proposal.TaskId) || !CanonicalGuid(proposal.ScopeId) ||
            proposal.ExpiresAt.Offset != TimeSpan.Zero || proposal.ExpiresAt == DateTimeOffset.MaxValue ||
            !CanonicalDigest(proof.ArtifactDigest))
            return "INVALID_PROOF";
        if (proposal.ExpiresAt <= now)
            return "EXPIRED";
        // Reuse the existing least-privilege scope/competence preflight, plus
        // the owner's exact approved role assignment for this rehearsal.
        if (!Evaluate(proposal, now).CanSubmitForReview ||
            proposal.Requester != new Agent("ana", "COORDINATION") ||
            proposal.Recipient != new Agent("rebeca", "RESEARCH") ||
            proposal.RiskReviewer != new Agent("carlos", "RISK") ||
            !RoleMatches(proof.Requester, proposal.Requester, proposal.ExpiresAt) ||
            !RoleMatches(proof.TechnicalReviewer, proposal.Recipient, proposal.ExpiresAt) ||
            !RoleMatches(proof.RiskReviewer, proposal.RiskReviewer, proposal.ExpiresAt) ||
            proof.Owner is not { Role: "OWNER" } || !CanonicalGuid(proof.Owner.Id) ||
            !ValidLease(proof.Owner, proposal.ExpiresAt))
            return "INVALID_PROOF";

        if (new[] { proof.Requester.CredentialId, proof.TechnicalReviewer.CredentialId,
                proof.RiskReviewer.CredentialId, proof.Owner.CredentialId }.Distinct().Count() != 4)
            return "INVALID_PROOF";
        return null;
    }

    private static bool RoleMatches(RoleProof? proof, Agent agent, DateTimeOffset expiresAt) =>
        proof is not null && proof.Id == agent.Id && proof.Role == agent.Role && ValidLease(proof, expiresAt);

    private static bool ValidLease(RoleProof proof, DateTimeOffset expiresAt) =>
        proof.CredentialId != Guid.Empty && proof.LeaseExpiresAt.Offset == TimeSpan.Zero &&
        proof.LeaseExpiresAt != DateTimeOffset.MaxValue && proof.LeaseExpiresAt >= expiresAt;

    private static bool CanonicalGuid(string? value) =>
        Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty && id.ToString("D") == value;

    private static bool CanonicalDigest(string? value) =>
        value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') &&
        value.Any(c => c != '0');
}
