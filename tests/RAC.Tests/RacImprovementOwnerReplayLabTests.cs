using System.Security.Cryptography;
using RAC.Api;
using static RAC.Api.RacImprovementOwnerReplayLab;

namespace RAC.Tests;

public sealed class RacImprovementOwnerReplayLabTests
{
    private static RacImprovementOwnerSignature.Statement NewStatement(DateTimeOffset now) =>
        new(Guid.NewGuid(), "MEL-000001", new string('A', 64), "APROVADA",
            new string('B', 64), Guid.NewGuid(), now.AddMinutes(10));

    private static byte[] Sign(ECDsa key, RacImprovementOwnerSignature.Statement statement) =>
        key.SignData(RacImprovementOwnerSignature.CanonicalBytes(statement),
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    [Fact]
    public void Invalid_or_expired_evidence_does_not_consume_request()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var s = NewStatement(now);
        var pub = key.ExportSubjectPublicKeyInfo();
        var sig = Sign(key, s);
        var lab = new RacImprovementOwnerReplayLab(1);
        Assert.Equal(Outcome.InvalidSignature, lab.TryRecord(s, s.SignerId, pub, [1], now));
        Assert.Equal(Outcome.InvalidSignature, lab.TryRecord(s, s.SignerId, pub, sig, now.AddMinutes(11)));
        Assert.Equal(Outcome.Recorded, lab.TryRecord(s, s.SignerId, pub, sig, now));
    }

    [Fact]
    public void Signed_variant_of_recorded_request_is_duplicate_and_capacity_fails_closed()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var s = NewStatement(now);
        var pub = key.ExportSubjectPublicKeyInfo();
        var lab = new RacImprovementOwnerReplayLab(1);
        Assert.Equal(Outcome.Recorded, lab.TryRecord(s, s.SignerId, pub, Sign(key, s), now));
        var variant = s with { ExpiresUtc = now.AddMinutes(30), TargetStatus = "REJEITADA" };
        Assert.Equal(Outcome.DuplicateRequest, lab.TryRecord(variant, s.SignerId, pub,
            Sign(key, variant), now.AddMinutes(11)));
        var next = NewStatement(now);
        Assert.Equal(Outcome.CapacityReached, lab.TryRecord(next, next.SignerId, pub, Sign(key, next), now));
    }

    [Fact]
    public async Task Concurrent_replays_are_recorded_only_once()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var s = NewStatement(now);
        var pub = key.ExportSubjectPublicKeyInfo();
        var sig = Sign(key, s);
        var lab = new RacImprovementOwnerReplayLab();
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 32)
            .Select(_ => Task.Run(() => lab.TryRecord(s, s.SignerId, pub, sig, now))));
        Assert.Single(outcomes, x => x == Outcome.Recorded);
        Assert.Equal(31, outcomes.Count(x => x == Outcome.DuplicateRequest));
    }
}
