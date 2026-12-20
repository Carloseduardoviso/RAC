using System.Security.Cryptography;
using System.Text;

namespace RAC.Application;

/// <summary>Detached evidence attestation against an independently pinned RSA public key.
/// Signature verification is not a human approval, custody ledger or trading permission.</summary>
public static class ResearchAbstentionAuditAttestation
{
    public const int MaximumKeyBytes = 2048;
    public const int MaximumSignatureBytes = 512;
    private static readonly byte[] Domain = Encoding.ASCII.GetBytes("RAC-FORECAST-ABSTENTION-ATTESTATION-V1\0");

    public sealed record Result(bool SignatureVerified, bool ReplayConsistent, string Reason)
    {
        public bool TradingAuthorized => false;
    }

    // Fixed-length hashes following a domain separator, in input/report order.
    public static byte[] SigningPayload(byte[] input, byte[] report)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(report);
        if (input.Length == 0 || input.Length > ResearchAbstentionAudit.MaximumBytes ||
            report.Length == 0 || report.Length > ResearchAbstentionAuditVerification.MaximumReportBytes)
            throw new InvalidDataException("Attestation data outside limits.");
        return [.. Domain, .. SHA256.HashData(input), .. SHA256.HashData(report)];
    }

    public static Result Verify(byte[] input, byte[] report, byte[] publicKeySpki,
        byte[] signature, string expectedKeySha256, DateTimeOffset now)
    {
        if (publicKeySpki is null || signature is null || expectedKeySha256 is null ||
            publicKeySpki.Length == 0 || publicKeySpki.Length > MaximumKeyBytes ||
            signature.Length == 0 || signature.Length > MaximumSignatureBytes ||
            expectedKeySha256.Length != 64)
            return new(false, false, "ATTESTATION_FORMAT_INVALID");
        try
        {
            var pin = Convert.FromHexString(expectedKeySha256);
            if (!CryptographicOperations.FixedTimeEquals(pin, SHA256.HashData(publicKeySpki)))
                return new(false, false, "TRUSTED_KEY_PIN_MISMATCH");
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(publicKeySpki, out int consumed);
            if (consumed != publicKeySpki.Length || rsa.KeySize is not (2048 or 3072 or 4096) ||
                signature.Length != rsa.KeySize / 8)
                return new(false, false, "ATTESTATION_KEY_OR_SIGNATURE_INVALID");
            if (!rsa.VerifyData(SigningPayload(input, report), signature,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                return new(false, false, "ATTESTATION_SIGNATURE_INVALID");
            var replay = ResearchAbstentionAuditVerification.Verify(input, report, now);
            return new(true, replay.Consistent, replay.Consistent
                ? "PINNED_KEY_SIGNATURE_AND_REPLAY_VERIFIED"
                : "SIGNED_REPORT_REPLAY_FAILED");
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or
            InvalidDataException or ArgumentException)
        {
            return new(false, false, "ATTESTATION_INVALID");
        }
    }
}
