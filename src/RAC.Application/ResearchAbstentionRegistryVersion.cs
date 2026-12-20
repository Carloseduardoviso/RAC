using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Checks a versioned trust snapshot against an independently retained checkpoint.
/// Neither the candidate envelope nor its receipt is a source of trust by itself.</summary>
public static class ResearchAbstentionRegistryVersion
{
    public const int MaximumEnvelopeBytes = 384 * 1024;
    public sealed record Checkpoint(long Version, string EnvelopeSha256, DateTimeOffset IssuedUtc);
    public sealed record Envelope(string Schema, long Version, string PreviousEnvelopeSha256, string RegistryBase64);
    public sealed record Result(bool VersionVerified, bool RegistryVerified, bool SignatureVerified,
        bool ReplayConsistent, string Reason, Checkpoint? NextCheckpoint)
    {
        public bool TradingAuthorized => false;
    }

    public static Result Verify(byte[] input, byte[] report, byte[] envelope, byte[] signature,
        string sourceId, string trustedEnvelopeSha256, Checkpoint? trustedCheckpoint, DateTimeOffset now)
    {
        Result Reject(string reason) => new(false,false,false,false,reason,null);
        if (envelope is null || envelope.Length is < 1 or > MaximumEnvelopeBytes ||
            trustedCheckpoint is null || trustedCheckpoint.Version < 1 ||
            trustedCheckpoint.IssuedUtc.Offset != TimeSpan.Zero || trustedCheckpoint.IssuedUtc > now ||
            !ValidHash(trustedCheckpoint.EnvelopeSha256) || !ValidHash(trustedEnvelopeSha256))
            return Reject("TRUSTED_CHECKPOINT_OR_ENVELOPE_INVALID");
        try
        {
            var actual = Convert.ToHexString(SHA256.HashData(envelope));
            if (!string.Equals(actual,trustedEnvelopeSha256,StringComparison.OrdinalIgnoreCase))
                return Reject("ENVELOPE_PIN_MISMATCH");
            using var document=JsonDocument.Parse(envelope);
            var root=document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Reject("ENVELOPE_FORMAT_INVALID");
            var fields=root.EnumerateObject().Select(p=>p.Name).ToArray();
            if (fields.Length != 4 || !fields.ToHashSet(StringComparer.Ordinal).SetEquals(
                ["Schema","Version","PreviousEnvelopeSha256","RegistryBase64"]))
                return Reject("ENVELOPE_FORMAT_INVALID");
            var candidate=JsonSerializer.Deserialize<Envelope>(envelope) ?? throw new InvalidDataException();
            if (candidate.Schema != "RAC_RESEARCH_REGISTRY_ENVELOPE_V1" || candidate.Version < 1 ||
                !ValidHash(candidate.PreviousEnvelopeSha256) || candidate.RegistryBase64 is null)
                return Reject("ENVELOPE_FORMAT_INVALID");
            if (candidate.Version < trustedCheckpoint.Version)
                return Reject("REGISTRY_VERSION_ROLLBACK");
            bool same=candidate.Version == trustedCheckpoint.Version;
            if (same && !string.Equals(actual,trustedCheckpoint.EnvelopeSha256,StringComparison.OrdinalIgnoreCase))
                return Reject("REGISTRY_VERSION_CONFLICT");
            if (!same && (trustedCheckpoint.Version == long.MaxValue ||
                candidate.Version != trustedCheckpoint.Version+1 ||
                !string.Equals(candidate.PreviousEnvelopeSha256,trustedCheckpoint.EnvelopeSha256,StringComparison.OrdinalIgnoreCase)))
                return Reject("REGISTRY_CHAIN_DISCONTINUITY");
            var registry=Convert.FromBase64String(candidate.RegistryBase64);
            if (registry.Length is < 1 or > ResearchAbstentionTrustedRegistry.MaximumRegistryBytes)
                return Reject("REGISTRY_SIZE_INVALID");
            using var registryDoc=JsonDocument.Parse(registry);
            if (!registryDoc.RootElement.TryGetProperty("IssuedUtc",out var issue) ||
                !issue.TryGetDateTimeOffset(out var issued) || issued.Offset != TimeSpan.Zero ||
                (same ? issued != trustedCheckpoint.IssuedUtc : issued <= trustedCheckpoint.IssuedUtc))
                return Reject("REGISTRY_ISSUE_TIME_NOT_MONOTONIC");
            var validated=ResearchAbstentionTrustedRegistry.Verify(input,report,registry,signature,sourceId,
                Convert.ToHexString(SHA256.HashData(registry)),now);
            // Advance the proposed trusted registry checkpoint even if this particular evidence is rejected.
            return new(true,validated.RegistryVerified,validated.SignatureVerified,validated.ReplayConsistent,
                validated.Reason,validated.RegistryVerified ? new Checkpoint(candidate.Version,actual,issued) : null);
        }
        catch(Exception ex) when(ex is JsonException or FormatException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            return Reject("ENVELOPE_OR_REGISTRY_INVALID");
        }
    }

    private static bool ValidHash(string? hash)=>hash is {Length:64} && hash.All(char.IsAsciiHexDigit);
}
