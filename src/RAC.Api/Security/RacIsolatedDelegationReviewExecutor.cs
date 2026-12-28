using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using static RAC.Api.Security.RacIsolatedDelegationRehearsal;

namespace RAC.Api.Security;

/// <summary>
/// Fixed, bounded synthetic review consumer of the isolated delegation journal.
/// It verifies a fixture artifact and persists a single receipt, never dispatches
/// work to a real agent, grants permissions, or invokes an external tool.
/// </summary>
public sealed class RacIsolatedDelegationReviewExecutor(RacIsolatedDelegationSqlJournal journal)
{
    public sealed record Request(Guid RunId, TaskProof Proof, RoleProof Actor, string Artifact);
    public sealed record Receipt(Guid RunId, Guid CredentialId, Guid TaskId, Guid ScopeId,
        string ArtifactDigest, int ArtifactBytes, long DelegationVersion, DateTimeOffset ReviewedUtc);
    public sealed record Result(string Code, bool Executed, bool Replay, Receipt? Review)
    {
        public bool IdentityVerified => false;
        public bool GrantsPermission => false;
        public bool TradingAuthorized => false;
    }

    public Task<Result> RunAsync(Request request, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return journal.ReviewAsync(request, now, ct);
    }

    internal static Result Denied(string code) => new(code, false, false, null);

    // Called exclusively inside the journal's serializable transaction and
    // exclusive application lock. No delegate or external side effect is accepted.
    internal static async Task<Result> ReviewWithinTransactionAsync(
        SqlConnection connection, SqlTransaction tx, Request request, Outcome approval,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!approval.CanRehearse || approval.State != "OWNER_APPROVED" || approval.Version != 4)
            return Denied(approval.Code);
        var proof = request.Proof;
        if (request.RunId == Guid.Empty || request.Actor is null ||
            request.Actor != proof.TechnicalReviewer || request.Actor.LeaseExpiresAt.Offset != TimeSpan.Zero)
            return Denied("EXECUTOR_MISMATCH");
        if (request.Artifact is not { Length: > 0 and <= 4096 })
            return Denied("INVALID_ARTIFACT");
        byte[] bytes;
        try { bytes = new UTF8Encoding(false, true).GetBytes(request.Artifact); }
        catch (EncoderFallbackException) { return Denied("INVALID_ARTIFACT"); }
        if (bytes.Length > 4096) return Denied("INVALID_ARTIFACT");
        var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (digest != proof.ArtifactDigest) return Denied("ARTIFACT_MISMATCH");

        // Independently seeded synthetic registry. The exact four IDs, roles
        // and leases must still match; another credential for the same role
        // cannot substitute. No actual authentication is inferred.
        foreach (var role in new[] { proof.Requester, proof.TechnicalReviewer, proof.RiskReviewer, proof.Owner })
        {
            await using var query = new SqlCommand(
                "SELECT AgentId, [Role], ExpiresUtc, RevokedUtc FROM dbo.DelegationRehearsalCredential WHERE Id=@id",
                connection, tx) { CommandTimeout = 15 };
            query.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = role.CredentialId;
            await using var rows = await query.ExecuteReaderAsync(ct);
            if (!await rows.ReadAsync(ct) || rows.GetString(0) != role.Id || rows.GetString(1) != role.Role ||
                !rows.IsDBNull(3)) return Denied("FIXTURE_CREDENTIAL_INVALID");
            var expiry = rows.GetFieldValue<DateTimeOffset>(2);
            if (expiry.Offset != TimeSpan.Zero || expiry != role.LeaseExpiresAt ||
                expiry <= now || expiry < proof.Proposal.ExpiresAt || await rows.ReadAsync(ct))
                return Denied("FIXTURE_CREDENTIAL_INVALID");
        }

        var taskId = Guid.ParseExact(proof.Proposal.TaskId, "D");
        var scopeId = Guid.ParseExact(proof.Proposal.ScopeId, "D");
        await using (var query = new SqlCommand(
            "SELECT RunId, CredentialId, TaskId, ScopeId, ArtifactDigest, ArtifactBytes, DelegationVersion, ReviewedUtc " +
            "FROM dbo.DelegationRehearsalReview WHERE Id=1", connection, tx) { CommandTimeout = 15 })
        await using (var rows = await query.ExecuteReaderAsync(ct))
        {
            if (await rows.ReadAsync(ct))
            {
                var prior = new Receipt(rows.GetGuid(0), rows.GetGuid(1), rows.GetGuid(2), rows.GetGuid(3),
                    rows.GetString(4), rows.GetInt32(5), rows.GetInt64(6), rows.GetFieldValue<DateTimeOffset>(7));
                if (await rows.ReadAsync(ct) || prior.RunId == Guid.Empty ||
                    prior.CredentialId != request.Actor.CredentialId || prior.TaskId != taskId ||
                    prior.ScopeId != scopeId || prior.ArtifactDigest != digest || prior.ArtifactBytes != bytes.Length ||
                    prior.DelegationVersion != approval.Version || prior.ReviewedUtc.Offset != TimeSpan.Zero ||
                    prior.ReviewedUtc < approval.Audit[^1].OccurredAt || prior.ReviewedUtc > now ||
                    prior.ReviewedUtc >= proof.Proposal.ExpiresAt)
                    throw new InvalidOperationException("Inconsistent isolated review receipt.");
                return prior.RunId == request.RunId
                    ? new("REVIEW_REPLAY", false, true, prior)
                    : Denied("REVIEW_ALREADY_EXECUTED");
            }
        }

        // The only fixture effect is a receipt for verifying the supplied
        // artifact digest/length. It commits atomically with the journal clock.
        var receipt = new Receipt(request.RunId, request.Actor.CredentialId, taskId, scopeId,
            digest, bytes.Length, approval.Version, now);
        await using var insert = new SqlCommand(
            "INSERT dbo.DelegationRehearsalReview(Id,RunId,CredentialId,TaskId,ScopeId,ArtifactDigest,ArtifactBytes,DelegationVersion,ReviewedUtc) " +
            "VALUES(1,@run,@credential,@task,@scope,@digest,@bytes,@version,@utc)", connection, tx) { CommandTimeout = 15 };
        insert.Parameters.Add("@run", SqlDbType.UniqueIdentifier).Value = receipt.RunId;
        insert.Parameters.Add("@credential", SqlDbType.UniqueIdentifier).Value = receipt.CredentialId;
        insert.Parameters.Add("@task", SqlDbType.UniqueIdentifier).Value = receipt.TaskId;
        insert.Parameters.Add("@scope", SqlDbType.UniqueIdentifier).Value = receipt.ScopeId;
        insert.Parameters.Add("@digest", SqlDbType.Char, 64).Value = receipt.ArtifactDigest;
        insert.Parameters.Add("@bytes", SqlDbType.Int).Value = receipt.ArtifactBytes;
        insert.Parameters.Add("@version", SqlDbType.BigInt).Value = receipt.DelegationVersion;
        insert.Parameters.Add("@utc", SqlDbType.DateTimeOffset).Value = receipt.ReviewedUtc;
        if (await insert.ExecuteNonQueryAsync(ct) != 1)
            throw new InvalidOperationException("Isolated review receipt not appended.");
        return new("REVIEW_EXECUTED", true, false, receipt);
    }
}
