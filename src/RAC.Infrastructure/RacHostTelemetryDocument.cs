using System.Text.Json;

namespace RAC.Infrastructure;

/// <summary>
/// Portable, descriptive host measurement document. No authentication or
/// authority is established by parsing this document.
/// </summary>
public static class RacHostTelemetryDocument
{
    public const int MaxBytes = 4096;
    private const string Schema = "RAC_HOST_TELEMETRY_V1";
    private const string Source = "windows-host-physical";
    private static readonly string[] Fields =
        ["schema","sourceId","observedUtc","cpuPercent","ramPercent","storagePercent"];

    public static byte[] Encode(RacResourceHostReading reading)
    {
        Validate(reading);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("schema",Schema);
            writer.WriteString("sourceId",reading.SourceId);
            writer.WriteString("observedUtc",reading.ObservedUtc);
            WriteMetric(writer,"cpuPercent",reading.CpuPercent);
            WriteMetric(writer,"ramPercent",reading.RamPercent);
            WriteMetric(writer,"storagePercent",reading.StoragePercent);
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    public static RacResourceHostReading Decode(byte[] document, DateTimeOffset now, TimeSpan maxAge)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Length is < 1 or > MaxBytes || maxAge <= TimeSpan.Zero ||
            maxAge > TimeSpan.FromMinutes(5))
            throw new ArgumentException("Invalid telemetry document or freshness window.");

        try
        {
            using var json = JsonDocument.Parse(document, new JsonDocumentOptions
            {
                MaxDepth = 2,
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Expected a telemetry document.");
            var properties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in root.EnumerateObject())
                if (!Fields.Contains(field.Name,StringComparer.Ordinal) || !properties.Add(field.Name))
                    throw new ArgumentException("Unexpected or repeated telemetry field.");
            if (properties.Count != Fields.Length || root.GetProperty("schema").GetString() != Schema)
                throw new ArgumentException("Missing or unsupported telemetry fields.");
            var reading = new RacResourceHostReading(root.GetProperty("sourceId").GetString()!,
                root.GetProperty("observedUtc").GetDateTimeOffset(),
                Metric(root,"cpuPercent"),Metric(root,"ramPercent"),Metric(root,"storagePercent"));
            Validate(reading);
            if (reading.ObservedUtc > now || now - reading.ObservedUtc > maxAge)
                throw new ArgumentException("Telemetry observation is outside the freshness window.");
            return reading;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new ArgumentException("Invalid telemetry document.");
        }
    }

    private static void Validate(RacResourceHostReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (reading.SourceId != Source || reading.ObservedUtc.Offset != TimeSpan.Zero ||
            new[] {reading.CpuPercent,reading.RamPercent,reading.StoragePercent}.Any(v => v is < 0 or > 100))
            throw new ArgumentException("Invalid host telemetry observation.");
    }

    private static decimal? Metric(JsonElement root, string key)
    {
        var value = root.GetProperty(key);
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var number))
            throw new ArgumentException("Invalid telemetry metric.");
        return number;
    }

    private static void WriteMetric(Utf8JsonWriter writer, string key, decimal? value)
    {
        if (value is decimal number) writer.WriteNumber(key,number);
        else writer.WriteNull(key);
    }
}
