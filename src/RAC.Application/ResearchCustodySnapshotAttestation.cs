using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Application;

// Detached snapshot verification. A signature binds evidence, not a human acceptance or an execution permission.
public static class ResearchCustodySnapshotAttestation
{
    public const int MaxRowsPerKind=1024;
    private static readonly byte[] Domain=Encoding.ASCII.GetBytes("RAC-CUSTODY-SNAPSHOT-ATTESTATION-V1\0");

    public sealed record Snapshot(Guid StreamId,DateTimeOffset CapturedUtc,string Integrity,string RowsSha256,
        int Notices,int Receipts,int Resolutions,int ValidTransitions,int OpenIncidents,int ResolvedIncidents);
    public sealed record Result(bool SignatureVerified,bool SnapshotMatched,string Reason)
    {
        public bool IndependentAcceptance=>false;
        public bool TradingAuthorized=>false;
    }

    public static byte[] SigningPayload(Snapshot value)
    {
        if(!Valid(value))throw new ArgumentException("Invalid custody snapshot.");
        return [..Domain,..JsonSerializer.SerializeToUtf8Bytes(value)];
    }

    public static string CheckpointSha256(Snapshot snapshot)=>Convert.ToHexString(SHA256.HashData(SigningPayload(snapshot)));

    public static Result Verify(Snapshot signed,Snapshot current,Guid expectedStreamId,
        byte[] publicKeySpki,byte[] signature,string expectedKeySha256,string expectedCheckpointSha256,DateTimeOffset now,TimeSpan maximumAge)
    {
        if(!Valid(signed) || !Valid(current) || expectedStreamId==Guid.Empty ||
            signed.StreamId!=expectedStreamId || current.StreamId!=expectedStreamId ||
            now.Offset!=TimeSpan.Zero || maximumAge<=TimeSpan.Zero || maximumAge>TimeSpan.FromDays(7) ||
            signed.CapturedUtc>now || current.CapturedUtc>now || signed.CapturedUtc>current.CapturedUtc ||
            now-signed.CapturedUtc>maximumAge || now-current.CapturedUtc>TimeSpan.FromMinutes(5))
            return new(false,false,"SNAPSHOT_SCOPE_OR_TIME_INVALID");
        if(publicKeySpki is not {Length:>0 and <=2048} || signature is not {Length:>0 and <=512} ||
            expectedKeySha256 is not {Length:64} || expectedCheckpointSha256 is not {Length:64})
            return new(false,false,"ATTESTATION_FORMAT_INVALID");
        try
        {
            if(!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expectedKeySha256),SHA256.HashData(publicKeySpki)))
                return new(false,false,"TRUSTED_KEY_PIN_MISMATCH");
            if(!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expectedCheckpointSha256),SHA256.HashData(SigningPayload(signed))))
                return new(false,false,"TRUSTED_CHECKPOINT_PIN_MISMATCH");
            using var rsa=RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(publicKeySpki,out var consumed);
            if(consumed!=publicKeySpki.Length || rsa.KeySize is not (2048 or 3072 or 4096) ||
                signature.Length!=rsa.KeySize/8 ||
                !rsa.VerifyData(SigningPayload(signed),signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pss))
                return new(false,false,"ATTESTATION_SIGNATURE_INVALID");
            if(signed.Integrity!="MATCHED" || current.Integrity!="MATCHED")
                return new(true,false,"CUSTODY_INTEGRITY_INCOMPLETE");
            // Equality includes all evidence counters and digest; capture time is the only ignored field.
            if(signed!=(current with {CapturedUtc=signed.CapturedUtc}))
                return new(true,false,"CUSTODY_SNAPSHOT_CHANGED");
            return new(true,true,"PINNED_SIGNATURE_AND_CURRENT_SNAPSHOT_MATCHED");
        }
        catch(Exception ex) when(ex is CryptographicException or ArgumentException or FormatException)
        {return new(false,false,"ATTESTATION_INVALID");}
    }

    private static bool Valid(Snapshot? value)=>value is not null && value.StreamId!=Guid.Empty &&
        value.CapturedUtc.Offset==TimeSpan.Zero && value.Integrity is ("MATCHED" or "INCOMPLETE" or "NO_EVIDENCE") &&
        value.RowsSha256 is {Length:64} && value.RowsSha256.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F') &&
        Bounded(value.Notices) && Bounded(value.Receipts) && Bounded(value.Resolutions) &&
        Bounded(value.ValidTransitions) && Bounded(value.OpenIncidents) && Bounded(value.ResolvedIncidents) &&
        value.ValidTransitions<=value.Notices && (value.Integrity!="MATCHED" || value.OpenIncidents+value.ResolvedIncidents<=value.ValidTransitions) &&
        value.ResolvedIncidents<=value.Resolutions &&
        (value.Integrity!="MATCHED" || value.ValidTransitions>0);
    private static bool Bounded(int count)=>count is >=0 and <=MaxRowsPerKind;
}
