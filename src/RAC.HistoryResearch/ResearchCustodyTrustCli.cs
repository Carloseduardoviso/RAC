using RAC.Application;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

public static class ResearchCustodyTrustCli
{
    public static async Task<int> RunAsync(string[] args,TextWriter output,TextWriter error,DateTimeOffset now)
    {
        try
        {
            if(args.Length==2 && args[0]=="--custody-trust-payload")
            {
                var manifest=await ReadCanonicalAsync<ResearchCustodyTrustManifest.Manifest>(args[1]);
                WritePayload(output,ResearchCustodyTrustManifest.SigningPayload(manifest));
                return 0;
            }
            if(args.Length==2 && args[0]=="--custody-snapshot-payload")
            {
                var snapshot=await ReadCanonicalAsync<ResearchCustodySnapshotAttestation.Snapshot>(args[1]);
                WritePayload(output,ResearchCustodySnapshotAttestation.SigningPayload(snapshot));
                return 0;
            }
            if(args.Length!=12 || args[0]!="--verify-custody-trust" ||
                !Guid.TryParseExact(args[7],"D",out var stream) ||
                !long.TryParse(args[8],NumberStyles.None,CultureInfo.InvariantCulture,out var version) ||
                !int.TryParse(args[11],NumberStyles.None,CultureInfo.InvariantCulture,out var ageMinutes) ||
                ageMinutes is <1 or >10080)
            {
                error.WriteLine("Usage: --verify-custody-trust manifest.json root.der root-signature.bin signed.json current.json snapshot-signature.bin stream-guid trusted-version trusted-root-sha256 trusted-manifest-sha256 maximum-age-minutes");
                return 2;
            }
            var trust=await ReadCanonicalAsync<ResearchCustodyTrustManifest.Manifest>(args[1]);
            var root=await ReadBoundedAsync(args[2],2048);
            var rootSignature=await ReadBoundedAsync(args[3],512);
            var signed=await ReadCanonicalAsync<ResearchCustodySnapshotAttestation.Snapshot>(args[4]);
            var current=await ReadCanonicalAsync<ResearchCustodySnapshotAttestation.Snapshot>(args[5]);
            var signature=await ReadBoundedAsync(args[6],512);
            var result=ResearchCustodyTrustManifest.Verify(trust,root,rootSignature,args[9],version,args[10],
                stream,signed,current,signature,now,TimeSpan.FromMinutes(ageMinutes));
            output.WriteLine(JsonSerializer.Serialize(result));
            return result.ManifestVerified && result.SignatureVerified && result.SnapshotMatched?0:3;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or CryptographicException)
        {
            error.WriteLine("CUSTODY_TRUST_FAILED: "+ex.GetType().Name);
            return 3;
        }
    }
    private static void WritePayload(TextWriter output,byte[] payload)=>output.WriteLine(JsonSerializer.Serialize(new{
        PayloadBase64=Convert.ToBase64String(payload),Sha256=Convert.ToHexString(SHA256.HashData(payload)),TradingAuthorized=false}));
    private static async Task<T> ReadCanonicalAsync<T>(string path) where T:class
    {
        var raw=await ReadBoundedAsync(path,ResearchCustodyTrustManifest.MaximumManifestBytes);
        var parsed=JsonSerializer.Deserialize<T>(raw);
        if(parsed is null || !raw.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(parsed)))
            throw new InvalidDataException("Canonical JSON required; duplicate, unknown or ambiguous fields are rejected.");
        return parsed;
    }
    private static async Task<byte[]> ReadBoundedAsync(string path,int maximum)
    {
        await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <1 || stream.Length>maximum)throw new InvalidDataException("Input outside limits.");
        var bytes=new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes);
        if(stream.ReadByte()!=-1)throw new InvalidDataException("Input changed during read.");
        return bytes;
    }
}
