using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Application;

// Offline trust provisioning: a separately retained root pin and latest manifest pin are required.
// No private key, automatic key rotation or authority is provisioned by this component.
public static class ResearchCustodyTrustManifest
{
    public const int MaximumManifestBytes=16*1024;
    private static readonly byte[] Domain=Encoding.ASCII.GetBytes("RAC-CUSTODY-TRUST-MANIFEST-V1\0");

    public sealed record Manifest(Guid StreamId,long Version,DateTimeOffset IssuedUtc,DateTimeOffset NotBeforeUtc,
        DateTimeOffset ExpiresUtc,string State,string SignerSpkiBase64,string SignerSha256,string CheckpointSha256);
    public sealed record Result(bool ManifestVerified,bool SignatureVerified,bool SnapshotMatched,string Reason)
    {
        public bool IndependentAcceptance=>false;
        public bool TradingAuthorized=>false;
    }

    public static byte[] SigningPayload(Manifest manifest)
    {
        if(!Valid(manifest))throw new ArgumentException("Invalid custody trust manifest.");
        return [..Domain,..JsonSerializer.SerializeToUtf8Bytes(manifest)];
    }
    public static string ManifestSha256(Manifest manifest)=>Convert.ToHexString(SHA256.HashData(SigningPayload(manifest)));

    public static Result Verify(Manifest manifest,byte[] rootSpki,byte[] rootSignature,string expectedRootSha256,
        long expectedVersion,string expectedManifestSha256,Guid expectedStreamId,
        ResearchCustodySnapshotAttestation.Snapshot signed,ResearchCustodySnapshotAttestation.Snapshot current,
        byte[] snapshotSignature,DateTimeOffset now,TimeSpan maximumAge)
    {
        Result Reject(string reason)=>new(false,false,false,reason);
        if(!Valid(manifest) || expectedStreamId==Guid.Empty || expectedStreamId!=manifest.StreamId ||
            expectedVersion!=manifest.Version || now.Offset!=TimeSpan.Zero || manifest.IssuedUtc>now ||
            manifest.NotBeforeUtc>now || manifest.ExpiresUtc<=now)
            return Reject("TRUST_MANIFEST_SCOPE_VERSION_OR_TIME_INVALID");
        if(rootSpki is not {Length:>0 and <=2048} || rootSignature is not {Length:>0 and <=512} ||
            !HashFormat(expectedRootSha256) || !HashFormat(expectedManifestSha256))
            return Reject("TRUST_MANIFEST_FORMAT_INVALID");
        try
        {
            if(!Matches(expectedRootSha256,SHA256.HashData(rootSpki)))
                return Reject("TRUST_ROOT_PIN_MISMATCH");
            if(!Matches(expectedManifestSha256,SHA256.HashData(SigningPayload(manifest))))
                return Reject("TRUST_MANIFEST_PIN_MISMATCH");
            using var rsa=RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(rootSpki,out var consumed);
            if(consumed!=rootSpki.Length || !rsa.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(rootSpki) || rsa.KeySize is not (2048 or 3072 or 4096) ||
                rootSignature.Length!=rsa.KeySize/8 ||
                !rsa.VerifyData(SigningPayload(manifest),rootSignature,HashAlgorithmName.SHA256,RSASignaturePadding.Pss))
                return Reject("TRUST_ROOT_SIGNATURE_INVALID");
            if(manifest.State!="ACTIVE")return new(true,false,false,"TRUST_SIGNER_REVOKED");
            var signer=Convert.FromBase64String(manifest.SignerSpkiBase64);
            if(signer.Length is <1 or >2048 || !Matches(manifest.SignerSha256,SHA256.HashData(signer)) ||
                Matches(manifest.SignerSha256,SHA256.HashData(rootSpki)))
                return new(true,false,false,"TRUST_SIGNER_PIN_OR_SEPARATION_INVALID");
            using var signerRsa=RSA.Create();
            signerRsa.ImportSubjectPublicKeyInfo(signer,out var signerConsumed);
            if(signerConsumed!=signer.Length || signerRsa.KeySize is not (2048 or 3072 or 4096) ||
                !signerRsa.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(signer))
                return new(true,false,false,"TRUST_SIGNER_KEY_INVALID");
            if(signed is null || signed.CapturedUtc<manifest.NotBeforeUtc || signed.CapturedUtc>manifest.IssuedUtc)
                return new(true,false,false,"SNAPSHOT_OUTSIDE_TRUST_PERIOD");
            var result=ResearchCustodySnapshotAttestation.Verify(signed,current,expectedStreamId,
                signer,snapshotSignature,manifest.SignerSha256,manifest.CheckpointSha256,now,maximumAge);
            return new(true,result.SignatureVerified,result.SnapshotMatched,result.Reason);
        }
        catch(Exception ex) when(ex is CryptographicException or ArgumentException or FormatException)
        {return Reject("TRUST_MANIFEST_INVALID");}
    }

    private static bool Valid(Manifest? m)=>m is not null && m.StreamId!=Guid.Empty && m.Version>0 &&
        m.IssuedUtc.Offset==TimeSpan.Zero && m.NotBeforeUtc.Offset==TimeSpan.Zero && m.ExpiresUtc.Offset==TimeSpan.Zero &&
        m.NotBeforeUtc<=m.IssuedUtc && m.IssuedUtc<m.ExpiresUtc && m.ExpiresUtc-m.NotBeforeUtc<=TimeSpan.FromDays(30) &&
        m.State is ("ACTIVE" or "REVOKED") && m.SignerSpkiBase64 is {Length:>0 and <=2732} &&
        HashFormat(m.SignerSha256) && HashFormat(m.CheckpointSha256);
    private static bool HashFormat(string? value)=>value is {Length:64} && value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool Matches(string pin,byte[] hash)=>CryptographicOperations.FixedTimeEquals(Convert.FromHexString(pin),hash);
}
