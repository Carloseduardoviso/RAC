using System.Security.Cryptography;

namespace RAC.Api;

// Synthetic key lifecycle policy. The caller must supply a trusted snapshot in any future
// integration; this laboratory has no identity registry or production authorization.
public static class RacImprovementOwnerKeyPolicyLab
{
    public sealed record KeyWindow(Guid SignerId, string SpkiSha256,
        DateTimeOffset ValidFromUtc, DateTimeOffset ValidUntilUtc, DateTimeOffset? RevokedUtc);

    public static bool CanVerify(KeyWindow window, Guid signerId, byte[] publicKeySpki,
        DateTimeOffset now, DateTimeOffset statementExpiresUtc)
    {
        if (window is null || signerId == Guid.Empty || window.SignerId != signerId ||
            publicKeySpki is null || publicKeySpki.Length is < 1 or > 2048 ||
            window.ValidFromUtc >= window.ValidUntilUtc ||
            now < window.ValidFromUtc || now >= window.ValidUntilUtc ||
            statementExpiresUtc <= now || statementExpiresUtc > window.ValidUntilUtc ||
            window.RevokedUtc is not null)
            return false;

        // Any revocation in the snapshot fails closed, including inconsistent future dates.
        return string.Equals(window.SpkiSha256, Convert.ToHexString(SHA256.HashData(publicKeySpki)),
            StringComparison.Ordinal);
    }

    public static RacImprovementOwnerSignature.Verification Verify(
        KeyWindow window, RacImprovementOwnerSignature.Statement statement,
        Guid expectedSignerId, byte[] publicKeySpki, byte[] signature, DateTimeOffset now)
    {
        if (statement is null || !CanVerify(window, expectedSignerId, publicKeySpki, now, statement.ExpiresUtc))
            return new(false, false, false, false);
        return RacImprovementOwnerSignature.Verify(statement, expectedSignerId, publicKeySpki, signature, now);
    }
}
