using System.Security.Cryptography;
using RAC.Api;
using static RAC.Api.RacImprovementOwnerKeyPolicyLab;

namespace RAC.Tests;

public sealed class RacImprovementOwnerKeyPolicyLabTests
{
    [Fact]
    public void Only_current_pinned_unrevoked_key_can_verify_and_never_authorizes()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var signer = Guid.NewGuid();
        var pub = key.ExportSubjectPublicKeyInfo();
        var s = new RacImprovementOwnerSignature.Statement(Guid.NewGuid(), "MEL-000001",
            new string('A', 64), "APROVADA", new string('B', 64), signer, now.AddMinutes(10));
        var sig = key.SignData(RacImprovementOwnerSignature.CanonicalBytes(s), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var policy = new KeyWindow(signer, Convert.ToHexString(SHA256.HashData(pub)),
            now.AddMinutes(-1), now.AddMinutes(15), null);
        var result = Verify(policy, s, signer, pub, sig, now);
        Assert.True(result.SignatureMatchesPinnedKey);
        Assert.False(result.OwnerAuthorizationVerified);
        Assert.False(result.StatusTransitionAuthorized);
        Assert.False(result.FinancialAuthorization);
        foreach (var rejected in new[] {
            policy with { RevokedUtc = now },
            policy with { RevokedUtc = now.AddDays(1) },
            policy with { ValidFromUtc = now.AddSeconds(1) },
            policy with { ValidUntilUtc = now },
            policy with { ValidUntilUtc = now.AddMinutes(5) },
            policy with { SignerId = Guid.NewGuid() },
            policy with { SpkiSha256 = new string('A', 64) } })
            Assert.False(Verify(rejected, s, signer, pub, sig, now).SignatureMatchesPinnedKey);
        Assert.False(Verify(policy, s, signer, otherKey.ExportSubjectPublicKeyInfo(), sig, now).SignatureMatchesPinnedKey);
        Assert.False(Verify(policy, s, signer, pub, [1], now).SignatureMatchesPinnedKey);
    }
}
