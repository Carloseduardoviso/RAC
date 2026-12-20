using System.Text.Json;
using RAC.Application;

internal static class ResearchAbstentionAuditAttestCli
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 6)
        {
            Console.Error.WriteLine("Usage: --verify-signed-forecast-audit input.json report.json public-key.der signature.bin independently-trusted-key-sha256");
            return 2;
        }
        try
        {
            var input = await ReadBoundedAsync(args[1], ResearchAbstentionAudit.MaximumBytes);
            var report = await ReadBoundedAsync(args[2], ResearchAbstentionAuditVerification.MaximumReportBytes);
            var key = await ReadBoundedAsync(args[3], ResearchAbstentionAuditAttestation.MaximumKeyBytes);
            var signature = await ReadBoundedAsync(args[4], ResearchAbstentionAuditAttestation.MaximumSignatureBytes);
            var result = ResearchAbstentionAuditAttestation.Verify(input, report, key, signature,
                args[5], DateTimeOffset.UtcNow);
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.SignatureVerified && result.ReplayConsistent ? 0 : 3;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine("AUDIT_ATTESTATION_FAILED: " + ex.GetType().Name);
            return 3;
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(string path, int maximum)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length == 0 || stream.Length > maximum)
            throw new InvalidDataException("Attestation file outside limits.");
        var bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Input changed while reading.");
        return bytes;
    }
}
