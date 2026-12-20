using System.Text.Json;
using RAC.Application;

internal static class ResearchAbstentionAuditVerifyCli
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 3)
        {
            Console.Error.WriteLine("Usage: --verify-forecast-abstention-audit input.json report.json");
            return 2;
        }

        try
        {
            var input = await ReadBoundedAsync(args[1], ResearchAbstentionAudit.MaximumBytes);
            var report = await ReadBoundedAsync(args[2], ResearchAbstentionAuditVerification.MaximumReportBytes);
            var result = ResearchAbstentionAuditVerification.Verify(input, report, DateTimeOffset.UtcNow);
            Console.WriteLine(JsonSerializer.Serialize(result));
            return result.Consistent ? 0 : 3;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine("AUDIT_VERIFICATION_FAILED: " + ex.GetType().Name);
            return 3;
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(string path, int maximum)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length == 0 || stream.Length > maximum)
            throw new InvalidDataException("Input outside size limits.");
        var bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Input changed while reading.");
        return bytes;
    }
}
