using System.Security.Cryptography;
using RAC.Api;

namespace RAC.Tests;

public sealed class RacImprovementOwnerSignatureTests
{
    [Fact]
    public void Signature_only_matches_pinned_key_never_authorizes_owner_or_finances()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var signer = Guid.NewGuid();
        var statement = new RacImprovementOwnerSignature.Statement(Guid.NewGuid(), "MEL-000001",
            new string('A',64), "APROVADA", new string('B',64), signer, now.AddMinutes(10));
        var bytes = RacImprovementOwnerSignature.CanonicalBytes(statement);
        var signature = key.SignData(bytes, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var publicKey = key.ExportSubjectPublicKeyInfo();
        var result = RacImprovementOwnerSignature.Verify(statement, signer, publicKey, signature, now);
        Assert.True(result.SignatureMatchesPinnedKey);
        Assert.False(result.OwnerAuthorizationVerified);
        Assert.False(result.StatusTransitionAuthorized);
        Assert.False(result.FinancialAuthorization);
        foreach (var altered in new[] {
            statement with { TargetStatus = "REJEITADA" },
            statement with { RequestId = Guid.NewGuid() },
            statement with { ProposalDigest = new string('C',64) },
            statement with { EvidenceDigest = new string('D',64) },
            statement with { ExpiresUtc = now.AddHours(25) },
            statement with { SignerId = Guid.NewGuid() } })
            Assert.False(RacImprovementOwnerSignature.Verify(altered, signer, publicKey, signature, now).SignatureMatchesPinnedKey);
        Assert.False(RacImprovementOwnerSignature.Verify(statement, signer, other.ExportSubjectPublicKeyInfo(), signature, now).SignatureMatchesPinnedKey);
        Assert.False(RacImprovementOwnerSignature.Verify(statement, signer, publicKey, signature, now.AddMinutes(11)).SignatureMatchesPinnedKey);
        Assert.False(RacImprovementOwnerSignature.Verify(statement, signer, [1,2,3], signature, now).SignatureMatchesPinnedKey);
        Assert.False(RacImprovementOwnerSignature.Verify(statement, signer, publicKey, [1,2,3], now).SignatureMatchesPinnedKey);
    }
}
