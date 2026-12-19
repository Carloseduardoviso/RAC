using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RAC.Api;

// Laboratory protocol only: a pinned public key is a prerequisite, not proof of legal ownership.
// No persistence, endpoint, transition or financial authorization.
public static class RacImprovementOwnerSignature
{
    public sealed record Statement(Guid RequestId, string ProposalId, string ProposalDigest,
        string TargetStatus, string EvidenceDigest, Guid SignerId, DateTimeOffset ExpiresUtc);
    public sealed record Verification(bool SignatureMatchesPinnedKey,
        bool OwnerAuthorizationVerified, bool StatusTransitionAuthorized, bool FinancialAuthorization);

    public static byte[] CanonicalBytes(Statement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (statement.RequestId == Guid.Empty || statement.SignerId == Guid.Empty ||
            !Regex.IsMatch(statement.ProposalId ?? "", @"\AMEL-[0-9]{6}\z") ||
            !Regex.IsMatch(statement.ProposalDigest ?? "", @"\A[A-F0-9]{64}\z") ||
            !Regex.IsMatch(statement.EvidenceDigest ?? "", @"\A[A-F0-9]{64}\z") ||
            statement.TargetStatus is not ("TRIAGEM" or "APROVADA" or "REJEITADA" or "ADIADA"
                or "PLANEJADA" or "EM_EXECUCAO" or "HOMOLOGADA" or "APOSENTADA"))
            throw new ArgumentException("Invalid signature statement.");
        return Encoding.UTF8.GetBytes(string.Join("\n", "RAC-OWNER-EVIDENCE-V1",
            statement.RequestId.ToString("D"), statement.ProposalId, statement.ProposalDigest,
            statement.TargetStatus, statement.EvidenceDigest, statement.SignerId.ToString("D"),
            statement.ExpiresUtc.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
    }

    public static Verification Verify(Statement statement, Guid expectedSignerId,
        byte[] pinnedPublicKeySpki, byte[] signature, DateTimeOffset now)
    {
        var denied = new Verification(false, false, false, false);
        if (statement is null || expectedSignerId == Guid.Empty || statement.SignerId != expectedSignerId ||
            statement.ExpiresUtc <= now || statement.ExpiresUtc - now > TimeSpan.FromHours(24) ||
            pinnedPublicKeySpki is null || pinnedPublicKeySpki.Length is < 1 or > 2048 ||
            signature is null || signature.Length != 64)
            return denied;
        try
        {
            var bytes = CanonicalBytes(statement);
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(pinnedPublicKeySpki, out var read);
            if (read != pinnedPublicKeySpki.Length || key.KeySize != 256 ||
                key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
                return denied;
            var valid = key.VerifyData(bytes, signature, HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return new Verification(valid, false, false, false);
        }
        catch (ArgumentException) { return denied; }
        catch (CryptographicException) { return denied; }
    }
}
