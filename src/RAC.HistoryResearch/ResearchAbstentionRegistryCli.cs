using RAC.Application;
using System.Text.Json;

internal static class ResearchAbstentionRegistryCli
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 7)
        {
            Console.Error.WriteLine("Usage: --verify-registered-forecast-audit input.json report.json registry.json signature.bin source-id independently-trusted-registry-sha256");
            return 2;
        }
        try
        {
            var input = await ReadAsync(args[1], ResearchAbstentionAudit.MaximumBytes);
            var report = await ReadAsync(args[2], ResearchAbstentionAuditVerification.MaximumReportBytes);
            var registry = await ReadAsync(args[3], ResearchAbstentionTrustedRegistry.MaximumRegistryBytes);
            var signature = await ReadAsync(args[4], ResearchAbstentionAuditAttestation.MaximumSignatureBytes);
            var result = ResearchAbstentionTrustedRegistry.Verify(input,report,registry,signature,args[5],args[6],DateTimeOffset.UtcNow);
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.RegistryVerified && result.SignatureVerified && result.ReplayConsistent ? 0 : 3;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine("REGISTRY_VERIFICATION_FAILED: " + ex.GetType().Name);
            return 3;
        }
    }

    private static async Task<byte[]> ReadAsync(string path, int limit)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length < 1 || stream.Length > limit) throw new InvalidDataException();
        var data = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(data);
        if (stream.ReadByte() != -1) throw new InvalidDataException();
        return data;
    }
}
