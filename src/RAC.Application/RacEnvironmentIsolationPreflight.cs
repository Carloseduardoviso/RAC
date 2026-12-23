using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Declared environment boundary inventory and isolated restore preflight.
/// Digests are not authenticated infrastructure identities or actual permission evidence.
/// No discovery, provisioning, account, credential, deployment, or trading operation.</summary>
public static class RacEnvironmentIsolationPreflight
{
    private static readonly string[] Purposes =
        ["DEVELOPMENT","LABORATORY","TRAINING","SIMULATION","PAPER","TESTNET","PRODUCTION","DISASTER_RECOVERY"];

    public sealed record Boundary(string DataStoreSha256, string QueueSha256, string ServiceIdentitySha256,
        string CredentialScopeSha256, string AccountNamespaceSha256, string PermissionPolicySha256);
    public sealed record EnvironmentDeclaration(string Purpose, bool DeclaredConfigured, string? DataClass,
        Boundary? Resources, string? WritableScope, bool CrossEnvironmentAccess, bool ExternalOrdersEnabled,
        bool RealData, bool ExternalEgressEnabled);
    public sealed record Manifest(DateTimeOffset DeclaredUtc, TimeSpan MaxEvidenceAge,
        TimeSpan RpoTarget, TimeSpan RtoTarget, IReadOnlyList<EnvironmentDeclaration> Environments);
    public sealed record RestoreDeclaration(string SourcePurpose, string SourceDataStoreSha256,
        string TargetDataStoreSha256, string LineageSha256, RacRecoveryObjectiveAssessment.Evidence Evidence);
    public sealed record Result(string Status, int PurposeCount, int ConfiguredCount, string? ManifestSha256,
        IReadOnlyList<string> Findings)
    {
        public bool OperationallyVerified => false;
        public bool ResourceIdentityAuthenticated => false;
        public bool DataIsolationVerified => false;
        public bool PermissionIsolationVerified => false;
        public bool ProvisioningAuthorized => false;
        public bool ActivationAuthorized => false;
        public bool TestnetAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Result Assess(Manifest manifest, RestoreDeclaration? restore, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        if (manifest.Environments is null || manifest.Environments.Count > Purposes.Length)
            return new("BLOCK_REVIEW", Purposes.Length, 0, null, Array.AsReadOnly(new[] { "PURPOSE_COVERAGE_INVALID" }));
        var entries = manifest.Environments.ToArray();
        if (entries.Length != Purposes.Length || entries.Any(x => x is null ||
            !Purposes.Contains(x.Purpose, StringComparer.Ordinal)) ||
            entries.Select(x => x?.Purpose).Distinct(StringComparer.Ordinal).Count() != Purposes.Length)
            return new("BLOCK_REVIEW", Purposes.Length, 0, null, Array.AsReadOnly(new[] { "PURPOSE_COVERAGE_INVALID" }));
        var byPurpose = entries.ToDictionary(x => x.Purpose, StringComparer.Ordinal);
        var configured = entries.Where(x => x.DeclaredConfigured).ToArray();
        Result Answer(string status, string? hash = null) => new(status, Purposes.Length, configured.Length,
            hash, Array.AsReadOnly(findings.ToArray()));

        if (!Utc(now) || !Utc(manifest.DeclaredUtc) || manifest.DeclaredUtc > now ||
            manifest.MaxEvidenceAge <= TimeSpan.Zero || manifest.MaxEvidenceAge > TimeSpan.FromDays(30) ||
            now - manifest.DeclaredUtc > manifest.MaxEvidenceAge)
            findings.Add("MANIFEST_TIME_INVALID");
        if (manifest.RpoTarget <= TimeSpan.Zero || manifest.RpoTarget > TimeSpan.FromDays(1) ||
            manifest.RtoTarget <= TimeSpan.Zero || manifest.RtoTarget > TimeSpan.FromDays(1))
            findings.Add("RECOVERY_TARGET_INVALID");
        if (configured.Length == 0) findings.Add("NO_CONFIGURED_ENVIRONMENT");

        var allBoundaries = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var unsafeFlags = entry.CrossEnvironmentAccess || entry.ExternalOrdersEnabled ||
                entry.RealData || entry.ExternalEgressEnabled;
            if (!entry.DeclaredConfigured)
            {
                if (entry.Resources is not null || entry.DataClass is not null || entry.WritableScope is not null || unsafeFlags)
                    findings.Add("DISABLED_PURPOSE_HAS_METADATA");
                continue;
            }
            if (entry.Purpose is "TESTNET" or "PRODUCTION") findings.Add("RESTRICTED_PURPOSE_CONFIGURED");
            if (unsafeFlags || entry.WritableScope != entry.Purpose) findings.Add("SCOPE_VIOLATION");
            if (entry.Purpose == "DISASTER_RECOVERY" ? entry.DataClass != "RESTORE_SYNTHETIC_COPY" :
                entry.DataClass is not ("SYNTHETIC_ONLY" or "SYNTHETIC_AND_CACHED_PUBLIC"))
                findings.Add("DATA_CLASS_INVALID");
            if (entry.Resources is null)
            {
                findings.Add("BOUNDARY_INVALID");
                continue;
            }
            foreach (var digest in Digests(entry.Resources))
            {
                if (!Digest(digest)) findings.Add("BOUNDARY_INVALID");
                else if (!allBoundaries.Add(digest)) findings.Add("BOUNDARY_REUSED");
            }
        }

        var target = byPurpose["DISASTER_RECOVERY"];
        if (target.DeclaredConfigured || restore is not null)
        {
            if (restore is null || !target.DeclaredConfigured || target.Resources is null ||
                restore.SourcePurpose is null || !byPurpose.TryGetValue(restore.SourcePurpose, out var source) ||
                !source.DeclaredConfigured || source.Purpose is "TESTNET" or "PRODUCTION" or "DISASTER_RECOVERY" ||
                source.DataClass != "SYNTHETIC_ONLY" || source.RealData || source.Resources is null ||
                restore.SourceDataStoreSha256 != source.Resources.DataStoreSha256 ||
                restore.TargetDataStoreSha256 != target.Resources.DataStoreSha256 ||
                restore.SourceDataStoreSha256 == restore.TargetDataStoreSha256 ||
                !Digest(restore.LineageSha256) || allBoundaries.Contains(restore.LineageSha256) ||
                restore.Evidence is null || !RecoveryShape(restore.Evidence, manifest, now, allBoundaries, restore.LineageSha256))
                findings.Add("RESTORE_DECLARATION_INVALID");
            else
            {
                try
                {
                    var result = RacRecoveryObjectiveAssessment.Assess(restore.Evidence, manifest.RpoTarget, manifest.RtoTarget);
                    if (!result.IsolatedObjectivesMet) findings.Add("RECOVERY_OBJECTIVES_NOT_MET");
                }
                catch (ArgumentException) { findings.Add("RESTORE_DECLARATION_INVALID"); }
            }
        }

        if (findings.Count != 0) return Answer("BLOCK_REVIEW");
        // Hash the canonical fixed fields only. No arbitrary strings or network identifiers
        // reach serialization because each valid value is a closed code or a SHA256.
        var canonical = new
        {
            Schema = "RAC_ENVIRONMENT_DECLARED_ISOLATION_V1",
            manifest.DeclaredUtc, MaxEvidenceAgeTicks = manifest.MaxEvidenceAge.Ticks,
            RpoTargetTicks = manifest.RpoTarget.Ticks, RtoTargetTicks = manifest.RtoTarget.Ticks,
            Environments = entries.OrderBy(x => x.Purpose, StringComparer.Ordinal).ToArray(),
            Restore = restore
        };
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)));
        return Answer("DECLARED_ISOLATION_READY_FOR_REVIEW", hash);
    }

    private static bool RecoveryShape(RacRecoveryObjectiveAssessment.Evidence evidence, Manifest manifest,
        DateTimeOffset now, HashSet<string> boundaries, string lineage) =>
        Utc(evidence.IncidentUtc) && Utc(evidence.LatestKnownCheckpointUtc) && Utc(evidence.RecoveredCheckpointUtc) &&
        evidence.IncidentUtc >= manifest.DeclaredUtc && evidence.IncidentUtc <= now &&
        now - evidence.IncidentUtc <= manifest.MaxEvidenceAge &&
        evidence.RecoveryDuration > TimeSpan.Zero && evidence.RecoveryDuration <= now - evidence.IncidentUtc &&
        Digest(evidence.ExpectedCheckpointSha256) && Digest(evidence.RecoveredCheckpointSha256) &&
        !boundaries.Contains(evidence.ExpectedCheckpointSha256) && !boundaries.Contains(evidence.RecoveredCheckpointSha256) &&
        evidence.ExpectedCheckpointSha256 != lineage && evidence.RecoveredCheckpointSha256 != lineage;

    private static string[] Digests(Boundary resource) =>
        [resource.DataStoreSha256,resource.QueueSha256,resource.ServiceIdentitySha256,
            resource.CredentialScopeSha256,resource.AccountNamespaceSha256,resource.PermissionPolicySha256];
    private static bool Utc(DateTimeOffset value) => value != default && value.Offset == TimeSpan.Zero;
    private static bool Digest(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
