using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RAC.Application;

/// <summary>Offline audit of untrusted forecast evidence, with no authority to approve it.</summary>
public static class ResearchAbstentionAudit
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    public const int MaximumObservations = 10000;

    public sealed record Input
    {
        public required decimal BaselineProbability { get; init; }
        public required ResearchForecastCalibration.Observation[] Observations { get; init; }
    }

    public sealed record Report(string Schema, string InputSha256, DateTimeOffset EvaluatedUtc,
        ResearchForecastCalibration.Assessment Calibration, ResearchDecisionAbstention.Result Decision)
    {
        public bool TradingAuthorized => false;
    }

    public static Report Evaluate(byte[] input, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0 || input.Length > MaximumBytes)
            throw new InvalidDataException("Forecast input outside size limits.");
        using var document = JsonDocument.Parse(input);
        ValidateProperties(document.RootElement, ["BaselineProbability", "Observations"]);
        var rows = document.RootElement.GetProperty("Observations");
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > MaximumObservations)
            throw new InvalidDataException("Forecast observations outside limits.");
        foreach (var row in rows.EnumerateArray())
            ValidateProperties(row, ["ForecastIssuedUtc", "OutcomeObservedUtc", "Probability",
                "OutcomeOccurred", "OutOfSample", "SourceVerified"]);
        var parsed = JsonSerializer.Deserialize<Input>(input, new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("Missing forecast input.");
        var calibration = ResearchForecastCalibration.Evaluate(parsed.Observations, parsed.BaselineProbability, now);
        // The offline input is untrusted. Never infer independent verification or human approval.
        var decision = ResearchDecisionAbstention.Evaluate(parsed.Observations,
            parsed.BaselineProbability, now, false, false);
        return new("RAC_RESEARCH_ABSTENTION_AUDIT_V1",
            Convert.ToHexString(SHA256.HashData(input)), now.ToUniversalTime(), calibration, decision);
    }

    private static void ValidateProperties(JsonElement value, string[] expected)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Expected forecast object.");
        var names = value.EnumerateObject().Select(x => x.Name).ToArray();
        if (names.Length != expected.Length ||
            !names.ToHashSet(StringComparer.Ordinal).SetEquals(expected))
            throw new InvalidDataException("Missing, duplicate or unexpected forecast fields.");
    }
}
