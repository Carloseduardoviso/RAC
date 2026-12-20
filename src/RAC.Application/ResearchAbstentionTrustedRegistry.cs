using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Read-only, externally pinned registry snapshot. No key provisioning or approval.</summary>
public static class ResearchAbstentionTrustedRegistry
{
    public const int MaximumRegistryBytes = 256 * 1024;
    public const int MaximumKeys = 64;
    public sealed record Key(string SourceId, string PublicKeySpkiBase64, DateTimeOffset ValidFromUtc,
        DateTimeOffset ValidUntilUtc, DateTimeOffset? RevokedUtc);
    public sealed record Snapshot(string Schema, DateTimeOffset IssuedUtc, DateTimeOffset ExpiresUtc, Key[] Keys);
    public sealed record Result(bool RegistryVerified, bool SignatureVerified, bool ReplayConsistent, string Reason)
    {
        public bool TradingAuthorized => false;
    }

    public static Result Verify(byte[] input, byte[] report, byte[] registry, byte[] signature,
        string sourceId, string independentlyTrustedRegistrySha256, DateTimeOffset now)
    {
        if (registry is null || registry.Length == 0 || registry.Length > MaximumRegistryBytes ||
            independentlyTrustedRegistrySha256 is null || independentlyTrustedRegistrySha256.Length != 64 ||
            !ValidSource(sourceId))
            return new(false,false,false,"REGISTRY_FORMAT_INVALID");

        try
        {
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(independentlyTrustedRegistrySha256),
                SHA256.HashData(registry)))
                return new(false,false,false,"REGISTRY_PIN_MISMATCH");
            using var document = JsonDocument.Parse(registry);
            var root = document.RootElement;
            CheckFields(root, ["Schema","IssuedUtc","ExpiresUtc","Keys"]);
            var keys = root.GetProperty("Keys");
            if (keys.ValueKind != JsonValueKind.Array || keys.GetArrayLength() is < 1 or > MaximumKeys)
                return new(false,false,false,"REGISTRY_KEY_COUNT_INVALID");
            foreach (var key in keys.EnumerateArray())
                CheckFields(key, ["SourceId","PublicKeySpkiBase64","ValidFromUtc","ValidUntilUtc","RevokedUtc"]);
            var snapshot = JsonSerializer.Deserialize<Snapshot>(registry) ?? throw new InvalidDataException();
            if (snapshot.Schema != "RAC_RESEARCH_TRUSTED_REGISTRY_V1" ||
                !Utc(snapshot.IssuedUtc) || !Utc(snapshot.ExpiresUtc) ||
                snapshot.IssuedUtc > now || snapshot.ExpiresUtc <= now ||
                snapshot.ExpiresUtc <= snapshot.IssuedUtc ||
                snapshot.ExpiresUtc-snapshot.IssuedUtc > TimeSpan.FromDays(7))
                return new(false,false,false,"REGISTRY_SNAPSHOT_NOT_CURRENT");
            var sources = new HashSet<string>(StringComparer.Ordinal);
            var pins = new HashSet<string>(StringComparer.Ordinal);
            byte[]? selectedKey = null;
            Key? selected = null;
            foreach (var entry in snapshot.Keys)
            {
                if (!ValidSource(entry.SourceId) || !sources.Add(entry.SourceId) ||
                    entry.PublicKeySpkiBase64 is null || entry.PublicKeySpkiBase64.Length > 3000 ||
                    !Utc(entry.ValidFromUtc) || !Utc(entry.ValidUntilUtc) ||
                    entry.ValidFromUtc >= entry.ValidUntilUtc ||
                    (entry.RevokedUtc is DateTimeOffset revoked && (!Utc(revoked) || revoked > snapshot.IssuedUtc)))
                    return new(false,false,false,"REGISTRY_ENTRY_INVALID");
                var bytes = Convert.FromBase64String(entry.PublicKeySpkiBase64);
                if (bytes.Length is < 1 or > ResearchAbstentionAuditAttestation.MaximumKeyBytes)
                    return new(false,false,false,"REGISTRY_KEY_INVALID");
                using var rsa = RSA.Create();
                rsa.ImportSubjectPublicKeyInfo(bytes, out int consumed);
                if (consumed != bytes.Length || rsa.KeySize is not (2048 or 3072 or 4096) ||
                    !pins.Add(Convert.ToHexString(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo()))))
                    return new(false,false,false,"REGISTRY_KEY_INVALID_OR_DUPLICATE");
                if (entry.SourceId == sourceId) { selected=entry; selectedKey=bytes; }
            }
            if (selected is null || selectedKey is null)
                return new(true,false,false,"SOURCE_NOT_REGISTERED");
            // A revoked key is never accepted, even for historical evidence.
            if (selected.RevokedUtc is not null || now < selected.ValidFromUtc || now >= selected.ValidUntilUtc)
                return new(true,false,false,"SOURCE_KEY_REVOKED_OR_INACTIVE");
            if (report is null || report.Length is < 1 or > ResearchAbstentionAuditVerification.MaximumReportBytes)
                return new(true,false,false,"REPORT_SIZE_INVALID");
            using var parsedReport = JsonDocument.Parse(report);
            if (!parsedReport.RootElement.TryGetProperty("EvaluatedUtc", out var timestamp) ||
                !timestamp.TryGetDateTimeOffset(out var evaluated) ||
                evaluated < selected.ValidFromUtc || evaluated >= selected.ValidUntilUtc)
                return new(true,false,false,"REPORT_OUTSIDE_KEY_VALIDITY");
            var attestation = ResearchAbstentionAuditAttestation.Verify(input,report,selectedKey,signature,
                Convert.ToHexString(SHA256.HashData(selectedKey)),now);
            return new(true,attestation.SignatureVerified,attestation.ReplayConsistent,attestation.Reason);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or CryptographicException or
            FormatException or ArgumentException or InvalidOperationException)
        {
            return new(false,false,false,"REGISTRY_OR_REPORT_INVALID");
        }
    }

    private static bool Utc(DateTimeOffset value) => value.Offset == TimeSpan.Zero;
    private static bool ValidSource(string? value) => value is { Length: >= 1 and <= 64 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    private static void CheckFields(JsonElement value,string[] expected)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        var names=value.EnumerateObject().Select(p=>p.Name).ToArray();
        if (names.Length != expected.Length || !names.ToHashSet(StringComparer.Ordinal).SetEquals(expected))
            throw new InvalidDataException("Invalid registry fields.");
    }
}
