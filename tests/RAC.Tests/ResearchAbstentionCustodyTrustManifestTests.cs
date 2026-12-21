using RAC.Application;
using System.Security.Cryptography;
using System.Text.Json;
using Trust=RAC.Application.ResearchCustodyTrustManifest;
using Attestation=RAC.Application.ResearchCustodySnapshotAttestation;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyTrustManifestTests
{
    private static readonly DateTimeOffset Now=new(2026,12,21,12,0,0,TimeSpan.Zero);
    private static string Pin(byte[] key)=>Convert.ToHexString(SHA256.HashData(key));
    private static byte[] Sign(RSA rsa,byte[] payload)=>rsa.SignData(payload,HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
    private static Attestation.Snapshot Snapshot()=>new(Guid.NewGuid(),Now.AddMinutes(-2),"MATCHED",new string('A',64),4,4,1,2,0,1);
    private static Trust.Manifest Manifest(RSA signer,Attestation.Snapshot snapshot,long version=1)
    {
        var key=signer.ExportSubjectPublicKeyInfo();
        return new(snapshot.StreamId,version,Now.AddMinutes(-1),Now.AddDays(-1),Now.AddDays(1),
            "ACTIVE",Convert.ToBase64String(key),Pin(key),Attestation.CheckpointSha256(snapshot));
    }

    [Fact]
    public void Root_and_latest_manifest_pins_control_rotation_revocation_and_rollback()
    {
        using var root=RSA.Create(2048);
        using var initial=RSA.Create(2048);
        using var rotated=RSA.Create(2048);
        var snapshot=Snapshot();
        var first=Manifest(initial,snapshot);
        var latest=Manifest(rotated,snapshot,2);
        var current=snapshot with {CapturedUtc=Now};
        var rootKey=root.ExportSubjectPublicKeyInfo();
        var signature=Sign(rotated,Attestation.SigningPayload(snapshot));
        Trust.Result Check(Trust.Manifest candidate,Trust.Manifest expected,byte[] sig)=>
            Trust.Verify(candidate,rootKey,Sign(root,Trust.SigningPayload(candidate)),Pin(rootKey),
                expected.Version,Trust.ManifestSha256(expected),snapshot.StreamId,snapshot,current,sig,Now,TimeSpan.FromHours(1));
        var good=Check(latest,latest,signature);
        Assert.True(good.ManifestVerified);
        Assert.True(good.SignatureVerified);
        Assert.True(good.SnapshotMatched);
        Assert.False(good.IndependentAcceptance);
        Assert.False(good.TradingAuthorized);
        Assert.False(Check(first,latest,Sign(initial,Attestation.SigningPayload(snapshot))).ManifestVerified);
        Assert.False(Check(latest,latest,Sign(initial,Attestation.SigningPayload(snapshot))).SnapshotMatched);
        var replacement=Manifest(initial,snapshot,2);
        Assert.Equal("TRUST_MANIFEST_PIN_MISMATCH",Check(replacement,latest,signature).Reason);
        var revoked=latest with {Version=3,State="REVOKED"};
        Assert.Equal("TRUST_SIGNER_REVOKED",Check(revoked,revoked,signature).Reason);
        Assert.False(Check(latest,revoked,signature).SnapshotMatched);
        var expired=latest with {ExpiresUtc=Now};
        Assert.False(Check(expired,expired,signature).ManifestVerified);
        var wrongCheckpoint=latest with {CheckpointSha256=new string('B',64)};
        Assert.False(Check(wrongCheckpoint,wrongCheckpoint,signature).SnapshotMatched);
    }

    [Fact]
    public void Root_substitution_signature_tampering_and_same_key_are_rejected()
    {
        using var root=RSA.Create(2048);
        using var attacker=RSA.Create(2048);
        var snapshot=Snapshot();
        var key=root.ExportSubjectPublicKeyInfo();
        var manifest=Manifest(attacker,snapshot);
        var current=snapshot with {CapturedUtc=Now};
        var signerSignature=Sign(attacker,Attestation.SigningPayload(snapshot));
        Trust.Result Check(Trust.Manifest candidate,byte[] rootKey,byte[] sig,byte[] snapshotSig)=>
            Trust.Verify(candidate,rootKey,sig,Pin(key),candidate.Version,Trust.ManifestSha256(candidate),
                snapshot.StreamId,snapshot,current,snapshotSig,Now,TimeSpan.FromHours(1));
        var tampered=Sign(root,Trust.SigningPayload(manifest));tampered[0]^=1;
        Assert.False(Check(manifest,key,tampered,signerSignature).ManifestVerified);
        Assert.False(Check(manifest,attacker.ExportSubjectPublicKeyInfo(),Sign(attacker,Trust.SigningPayload(manifest)),signerSignature).ManifestVerified);
        byte[] malformed=[..attacker.ExportSubjectPublicKeyInfo(),0];
        var malformedManifest=manifest with {SignerSpkiBase64=Convert.ToBase64String(malformed),SignerSha256=Pin(malformed)};
        Assert.False(Check(malformedManifest,key,Sign(root,Trust.SigningPayload(malformedManifest)),signerSignature).SnapshotMatched);
        var same=Manifest(root,snapshot);
        Assert.Equal("TRUST_SIGNER_PIN_OR_SEPARATION_INVALID",
            Check(same,key,Sign(root,Trust.SigningPayload(same)),Sign(root,Attestation.SigningPayload(snapshot))).Reason);
    }

    [Fact]
    public async Task Offline_cli_generates_public_payload_and_verifies_without_private_key_files()
    {
        using var root=RSA.Create(2048);
        using var signer=RSA.Create(2048);
        var snapshot=Snapshot();
        var manifest=Manifest(signer,snapshot);
        var key=root.ExportSubjectPublicKeyInfo();
        var directory=Directory.CreateTempSubdirectory("rac-custody-trust-test-");
        try
        {
            string P(string name)=>Path.Combine(directory.FullName,name);
            await File.WriteAllBytesAsync(P("manifest.json"),JsonSerializer.SerializeToUtf8Bytes(manifest));
            await File.WriteAllBytesAsync(P("root.der"),key);
            await File.WriteAllBytesAsync(P("root.sig"),Sign(root,Trust.SigningPayload(manifest)));
            await File.WriteAllBytesAsync(P("signed.json"),JsonSerializer.SerializeToUtf8Bytes(snapshot));
            await File.WriteAllBytesAsync(P("current.json"),JsonSerializer.SerializeToUtf8Bytes(snapshot with {CapturedUtc=Now}));
            await File.WriteAllBytesAsync(P("snapshot.sig"),Sign(signer,Attestation.SigningPayload(snapshot)));
            using var output=new StringWriter();
            using var error=new StringWriter();
            Assert.Equal(0,await ResearchCustodyTrustCli.RunAsync(["--custody-trust-payload",P("manifest.json")],output,error,Now));
            using(var payload=JsonDocument.Parse(output.ToString()))
                Assert.Equal(Trust.ManifestSha256(manifest),payload.RootElement.GetProperty("Sha256").GetString());
            output.GetStringBuilder().Clear();
            string[] args=["--verify-custody-trust",P("manifest.json"),P("root.der"),P("root.sig"),P("signed.json"),P("current.json"),
                P("snapshot.sig"),snapshot.StreamId.ToString("D"),"1",Pin(key),Trust.ManifestSha256(manifest),"60"];
            Assert.Equal(0,await ResearchCustodyTrustCli.RunAsync(args,output,error,Now));
            using(var result=JsonDocument.Parse(output.ToString()))
                Assert.True(result.RootElement.GetProperty("SnapshotMatched").GetBoolean());
            // Noncanonical or duplicate/unknown JSON is not accepted.
            await File.AppendAllTextAsync(P("manifest.json")," ");
            Assert.Equal(3,await ResearchCustodyTrustCli.RunAsync(args,output,error,Now));
            Assert.Equal(6,directory.GetFiles().Length);
        }
        finally{directory.Delete(true);}
    }
}
