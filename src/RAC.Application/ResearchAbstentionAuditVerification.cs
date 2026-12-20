using System.Text.Json;

namespace RAC.Application;

/// <summary>Replays an offline report against its exact input. Consistency is not authenticity.</summary>
public static class ResearchAbstentionAuditVerification
{
    public const int MaximumReportBytes = 64 * 1024;

    public sealed record Result(bool Consistent, string Reason)
    {
        public bool TradingAuthorized => false;
    }

    public static Result Verify(byte[] input, byte[] report, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(report);
        if (report.Length == 0 || report.Length > MaximumReportBytes)
            return new(false, "REPORT_SIZE_INVALID");
        try
        {
            using var parsed = JsonDocument.Parse(report);
            var root = parsed.RootElement;
            if (root.ValueKind != JsonValueKind.Object || HasDuplicates(root) ||
                !root.TryGetProperty("EvaluatedUtc", out var date) ||
                date.ValueKind != JsonValueKind.String ||
                !date.TryGetDateTimeOffset(out var evaluated) ||
                evaluated.Offset != TimeSpan.Zero || evaluated > now)
                return new(false, "REPORT_STRUCTURE_OR_TIME_INVALID");

            var expected = ResearchAbstentionAudit.Evaluate(input, evaluated);
            using var canonical = JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(expected));
            if (!JsonElement.DeepEquals(root, canonical.RootElement))
                return new(false, "REPORT_REPLAY_MISMATCH");
            return new(true, "OFFLINE_REPLAY_CONSISTENT_NOT_AUTHENTICATED");
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            return new(false, "INVALID_INPUT_OR_REPORT");
        }
    }

    private static bool HasDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
                if (!seen.Add(property.Name) || HasDuplicates(property.Value)) return true;
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray())
                if (HasDuplicates(item)) return true;
        return false;
    }
}
