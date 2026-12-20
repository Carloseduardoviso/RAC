using System.Text.Json;
using RAC.Application;

internal static class ResearchAbstentionAuditCli
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 3)
        {
            Console.Error.WriteLine("Usage: --forecast-abstention-audit input.json new-report.json");
            return 2;
        }

        string? temporary = null;
        try
        {
            await using var input = new FileStream(args[1], FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length == 0 || input.Length > ResearchAbstentionAudit.MaximumBytes)
                throw new InvalidDataException("Forecast input outside size limits.");
            var bytes = new byte[(int)input.Length];
            await input.ReadExactlyAsync(bytes);
            if (input.ReadByte() != -1) throw new InvalidDataException("Input changed while reading.");
            var report = ResearchAbstentionAudit.Evaluate(bytes, DateTimeOffset.UtcNow);
            var output = Path.GetFullPath(args[2]);
            if (File.Exists(output)) throw new IOException("Report already exists; refusing overwrite.");
            temporary = output + "." + Guid.NewGuid().ToString("N") + ".partial";
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, report, new JsonSerializerOptions { WriteIndented = true });
                await stream.FlushAsync();
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, output, overwrite: false);
            temporary = null;
            Console.WriteLine("RESEARCH_ABSTENTION_AUDIT_SAVED");
            // Successful report creation is not research approval.
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            JsonException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine("RESEARCH_ABSTENTION_AUDIT_FAILED: " + ex.GetType().Name);
            return 3;
        }
        finally
        {
            if (temporary is not null && File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
