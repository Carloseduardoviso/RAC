using RAC.Application;
using System.Text.Json;
using System.Globalization;

internal static class ResearchAbstentionRegistryVersionCli
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 10)
        {
            Console.Error.WriteLine("Usage: --verify-versioned-forecast-audit input.json report.json envelope.json signature.bin source-id trusted-envelope-sha256 checkpoint-version checkpoint-sha256 checkpoint-issued-utc");
            return 2;
        }
        if (!long.TryParse(args[7],NumberStyles.None,CultureInfo.InvariantCulture,out var version) ||
            !DateTimeOffset.TryParseExact(args[9],"O",CultureInfo.InvariantCulture,DateTimeStyles.None,out var issued))
            return 2;
        try
        {
            var input=await ReadAsync(args[1],ResearchAbstentionAudit.MaximumBytes);
            var report=await ReadAsync(args[2],ResearchAbstentionAuditVerification.MaximumReportBytes);
            var envelope=await ReadAsync(args[3],ResearchAbstentionRegistryVersion.MaximumEnvelopeBytes);
            var signature=await ReadAsync(args[4],ResearchAbstentionAuditAttestation.MaximumSignatureBytes);
            var result=ResearchAbstentionRegistryVersion.Verify(input,report,envelope,signature,args[5],args[6],
                new(version,args[8],issued),DateTimeOffset.UtcNow);
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.NextCheckpoint is not null && result.SignatureVerified && result.ReplayConsistent ? 0 : 3;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine("VERSIONED_REGISTRY_FAILED: "+ex.GetType().Name);
            return 3;
        }
    }

    private static async Task<byte[]> ReadAsync(string path,int limit)
    {
        await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if (stream.Length < 1 || stream.Length > limit) throw new InvalidDataException();
        var data=new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(data);
        if(stream.ReadByte()!=-1)throw new InvalidDataException();
        return data;
    }
}
