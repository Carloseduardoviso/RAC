using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Metadata-only coverage audit of fictional, explicitly predeclared flows.
/// No personal values, access, destination connection, actual retention or
/// deletion, legal basis determination, consent verification or compliance claim.
/// </summary>
public static class RacSyntheticPrivacyFlowAudit
{
    private const int MaxRows = 1000;
    private const int MaxRetentionDays = 3650;

    public enum Classification { Metadata = 1, PseudonymousIdentifier = 2, Restricted = 3 }
    public enum Purpose { Diagnostics = 1, Audit = 2, Recovery = 3 }
    public enum Destination { IsolatedMemory = 1, IsolatedStore = 2 }

    public sealed record Request(DateTimeOffset AsOfUtc, DateTimeOffset PolicyDeclaredUtc,
        TimeSpan MaxEvidenceAge, string PolicySha256, bool SyntheticMode);
    public sealed record Binding(string FlowId, string FieldId, Classification DataClass,
        Purpose DeclaredPurpose, Destination DeclaredDestination, int RetentionDays);
    public sealed record Observation(string FlowId, string FieldId, Classification DataClass,
        Purpose DeclaredPurpose, Destination DeclaredDestination, int RetentionDays,
        string PolicySha256, string SourceEvidenceSha256, DateTimeOffset ObservedUtc);
    public sealed record Result(string Status, int ExpectedBindingCount, int MatchingBindingCount,
        int UnmatchedBindingCount, int UnexpectedObservationCount, IReadOnlyList<string> Findings,
        string EvidenceSha256)
    {
        public bool ComplianceVerified => false;
        public bool ConsentVerified => false;
        public bool AccessAuthorized => false;
        public bool DeletionAuthorized => false;
        public bool RetentionPolicyAuthorized => false;
        public bool IndependentEvidenceAuthenticated => false;
    }

    public static Result Build(Request request, IReadOnlyList<Binding> bindings,
        IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(observations);
        var declared = Snapshot(bindings, 1);
        var observed = Snapshot(observations, 0);
        var asOf = request.AsOfUtc.ToUniversalTime();
        var policyDeclared = request.PolicyDeclaredUtc.ToUniversalTime();
        if (!request.SyntheticMode || asOf == default || policyDeclared == default || policyDeclared > asOf ||
            request.MaxEvidenceAge <= TimeSpan.Zero || request.MaxEvidenceAge > TimeSpan.FromDays(30) ||
            !Digest(request.PolicySha256))
            throw new ArgumentException("Invalid declared synthetic privacy boundary.");

        if (declared.Any(x => x is null || !ValidBinding(x.FlowId, x.FieldId, x.DataClass,
            x.DeclaredPurpose, x.DeclaredDestination, x.RetentionDays)) ||
            declared.Select(x => (x.FlowId, x.FieldId)).Distinct().Count() != declared.Length)
            throw new ArgumentException("Invalid or conflicting declared synthetic bindings.");
        if (observed.Any(x => x is null || !ValidBinding(x.FlowId, x.FieldId, x.DataClass,
            x.DeclaredPurpose, x.DeclaredDestination, x.RetentionDays) ||
            !Digest(x.PolicySha256) || !Digest(x.SourceEvidenceSha256)))
            throw new ArgumentException("Invalid synthetic observation metadata.");

        var ordered = declared.OrderBy(x => x.FlowId, StringComparer.Ordinal)
            .ThenBy(x => x.FieldId, StringComparer.Ordinal).ToArray();
        var known = observed.Select(x => x with { ObservedUtc = x.ObservedUtc.ToUniversalTime() })
            .OrderBy(x => x.FlowId, StringComparer.Ordinal).ThenBy(x => x.FieldId, StringComparer.Ordinal)
            .ThenBy(x => x.DataClass).ThenBy(x => x.DeclaredPurpose).ThenBy(x => x.DeclaredDestination)
            .ThenBy(x => x.RetentionDays).ThenBy(x => x.PolicySha256, StringComparer.Ordinal)
            .ThenBy(x => x.SourceEvidenceSha256, StringComparer.Ordinal).ThenBy(x => x.ObservedUtc).ToArray();
        var expected = ordered.Select(x => (x.FlowId, x.FieldId)).ToHashSet();
        var byBinding = known.ToLookup(x => (x.FlowId, x.FieldId));
        var reused = known.GroupBy(x => x.SourceEvidenceSha256, StringComparer.Ordinal)
            .Where(g => g.Select(x => (x.FlowId, x.FieldId)).Distinct().Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        var unexpected = known.Count(x => !expected.Contains((x.FlowId, x.FieldId)));
        if (unexpected > 0)
            findings.Add("UNEXPECTED_OBSERVATION");

        var matching = 0;
        foreach (var rule in ordered)
        {
            var candidates = byBinding[(rule.FlowId, rule.FieldId)].ToArray();
            if (candidates.Length != 1)
            {
                findings.Add(candidates.Length == 0 ? "MISSING_OBSERVATION" : "AMBIGUOUS_OBSERVATION");
                continue;
            }
            var item = candidates[0];
            var valid = true;
            void Deny(string code) { findings.Add(code); valid = false; }
            // Comparison is exact to caller-declared synthetic metadata; no
            // inference that a shorter retention term or another purpose is lawful.
            if (item.DataClass != rule.DataClass || item.DeclaredPurpose != rule.DeclaredPurpose ||
                item.DeclaredDestination != rule.DeclaredDestination || item.RetentionDays != rule.RetentionDays)
                Deny("DECLARED_BINDING_MISMATCH");
            if (item.PolicySha256 != request.PolicySha256)
                Deny("POLICY_BINDING_MISMATCH");
            if (item.ObservedUtc == default || item.ObservedUtc < policyDeclared ||
                item.ObservedUtc > asOf || asOf - item.ObservedUtc > request.MaxEvidenceAge)
                Deny("OBSERVATION_TIME_INVALID_OR_STALE");
            if (reused.Contains(item.SourceEvidenceSha256))
                Deny("REUSED_OBSERVATION_EVIDENCE");
            if (valid)
                matching++;
        }

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_PRIVACY_FLOW_V1", AsOfUtc = asOf, PolicyDeclaredUtc = policyDeclared,
            MaxEvidenceAgeTicks = request.MaxEvidenceAge.Ticks, request.PolicySha256, request.SyntheticMode,
            DeclaredBindings = ordered, Observations = known
        })));
        return new(findings.Count == 0 && matching == ordered.Length ?
            "SYNTHETIC_PRIVACY_FLOW_COVERAGE_ONLY" : "INCOMPLETE_SYNTHETIC_PRIVACY_FLOW",
            ordered.Length, matching, ordered.Length - matching, unexpected,
            Array.AsReadOnly(findings.ToArray()), digest);
    }

    private static bool ValidBinding(string? flow, string? field, Classification classification,
        Purpose purpose, Destination destination, int retentionDays) =>
        FictionalId(flow, "synthetic-flow-") && FictionalId(field, "synthetic-field-") &&
        Enum.IsDefined(classification) && Enum.IsDefined(purpose) && Enum.IsDefined(destination) &&
        retentionDays is >= 0 and <= MaxRetentionDays;
    private static bool FictionalId(string? id, string prefix) => id is { Length: <= 80 } &&
        id.Length > prefix.Length && id.StartsWith(prefix, StringComparison.Ordinal) &&
        id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool Digest(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= 'A' and <= 'F' or >= '0' and <= '9');

    private static T[] Snapshot<T>(IReadOnlyList<T> source, int minimum)
    {
        var count = source.Count;
        if (count < minimum || count > MaxRows)
            throw new ArgumentException("Invalid synthetic metadata dimensions.");
        var result = new T[count];
        try
        {
            for (var i = 0; i < count; i++)
                result[i] = source[i];
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException("Declared metadata population changed.");
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException("Declared metadata population changed.");
        }
        if (source.Count != count)
            throw new ArgumentException("Declared metadata population changed.");
        return result;
    }
}
