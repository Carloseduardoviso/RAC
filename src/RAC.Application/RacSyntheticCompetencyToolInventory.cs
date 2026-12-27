using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Documentary inventory for a fictional specialist's canonical curriculum.
/// Caller-declared tool artifacts and receipts are never authenticated, executed,
/// or treated as training, certification, role, hiring or access authorization.
/// </summary>
public static class RacSyntheticCompetencyToolInventory
{
    private const int MaxBindings = 256;
    private static readonly TimeSpan MaxValidity = TimeSpan.FromDays(90);

    public sealed record Request(string MemberId, string Role, string PlanId, DateTimeOffset AsOfUtc,
        bool SyntheticMode);
    public sealed record Requirement(string ModuleId, string ToolId, string Version, string ArtifactSha256);
    public sealed record Evidence(string MemberId, string Role, string PlanId, string ModuleId,
        string ToolId, string Version, string ArtifactSha256, string Environment, string SourceEvidenceSha256,
        DateTimeOffset ObservedUtc, DateTimeOffset ReviewedUtc, DateTimeOffset ValidUntilUtc, bool Revoked);
    public sealed record ModuleCoverage(string ModuleId, int RequiredToolCount, int CoveredToolCount,
        IReadOnlyList<string> Findings);
    public sealed record Result(string Status, int ExpectedModuleCount, int FullyCoveredModuleCount,
        int ExpectedToolBindingCount, int CoveredToolBindingCount, IReadOnlyList<ModuleCoverage> Modules,
        string EvidenceSha256)
    {
        public bool IndependentEvidenceAuthenticated => false;
        public bool ToolHomologationVerified => false;
        public bool ToolUseAuthorized => false;
        public bool CertificationAuthorized => false;
        public bool ActivationAuthorized => false;
        public bool RoleChangeAuthorized => false;
        public bool HiringAuthorized => false;
    }

    public static Result Build(Request request, IReadOnlyList<Requirement> requirements,
        IReadOnlyList<Evidence> evidence)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(requirements);
        ArgumentNullException.ThrowIfNull(evidence);
        var declared = Snapshot(requirements);
        var receipts = Snapshot(evidence);
        var asOf = request.AsOfUtc.ToUniversalTime();
        if (!request.SyntheticMode || !FictionalId(request.MemberId) || asOf == default ||
            !RacOrganization.Specialists.Any(x => x.Role == request.Role))
            throw new ArgumentException("Invalid fictional specialist scope.");

        // Reuse the existing curriculum and exact plan identity. This does not
        // provision the fictional subject or assess its practical competency.
        var plan = RacOrganizationTrainingPolicy.Create(request.MemberId, request.Role);
        if (plan.PlanId != request.PlanId || plan.Status != "TRAINING_REQUIRED" ||
            plan.RequiredModules.Count == 0)
            throw new ArgumentException("Invalid canonical curriculum scope.");
        var modules = plan.RequiredModules.ToHashSet(StringComparer.Ordinal);
        if (declared.Any(x => x is null || !modules.Contains(x.ModuleId) || !FictionalId(x.ToolId) ||
            !ValidVersion(x.Version) || !Digest(x.ArtifactSha256)) ||
            declared.Select(x => (x.ModuleId, x.ToolId)).Distinct().Count() != declared.Length)
            throw new ArgumentException("Invalid or conflicting declared tool bindings.");
        var bindings = declared.ToDictionary(x => (x.ModuleId, x.ToolId));
        if (receipts.Any(x => x is null || x.MemberId != request.MemberId || x.Role != request.Role ||
            x.PlanId != request.PlanId || !bindings.ContainsKey((x.ModuleId, x.ToolId)) ||
            !ValidVersion(x.Version) || !Digest(x.ArtifactSha256) || !Digest(x.SourceEvidenceSha256) ||
            x.Environment is not { Length: > 0 and <= 40 } || !x.Environment.All(c =>
                c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_')))
            throw new ArgumentException("Invalid declared evidence scope.");

        var normalized = receipts.Select(x => x with
        {
            ObservedUtc = x.ObservedUtc.ToUniversalTime(),
            ReviewedUtc = x.ReviewedUtc.ToUniversalTime(),
            ValidUntilUtc = x.ValidUntilUtc.ToUniversalTime()
        }).OrderBy(x => x.ModuleId, StringComparer.Ordinal).ThenBy(x => x.ToolId, StringComparer.Ordinal)
            .ThenBy(x => x.Version, StringComparer.Ordinal).ThenBy(x => x.ArtifactSha256, StringComparer.Ordinal)
            .ThenBy(x => x.Environment, StringComparer.Ordinal).ThenBy(x => x.SourceEvidenceSha256, StringComparer.Ordinal)
            .ThenBy(x => x.ObservedUtc).ThenBy(x => x.ReviewedUtc).ThenBy(x => x.ValidUntilUtc)
            .ThenBy(x => x.Revoked).ToArray();
        var orderedBindings = declared.OrderBy(x => x.ModuleId, StringComparer.Ordinal)
            .ThenBy(x => x.ToolId, StringComparer.Ordinal).ToArray();
        var byModule = orderedBindings.ToLookup(x => x.ModuleId, StringComparer.Ordinal);
        var byBinding = normalized.ToLookup(x => (x.ModuleId, x.ToolId));
        var reused = normalized.GroupBy(x => x.SourceEvidenceSha256, StringComparer.Ordinal)
            .Where(g => g.Select(x => (x.ModuleId, x.ToolId)).Distinct().Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);

        var coverage = new List<ModuleCoverage>();
        foreach (var module in modules.Order(StringComparer.Ordinal))
        {
            var required = byModule[module].ToArray();
            var findings = new SortedSet<string>(StringComparer.Ordinal);
            var covered = 0;
            if (required.Length == 0)
                findings.Add("TOOL_REQUIREMENT_NOT_DECLARED");
            foreach (var item in required)
            {
                var candidates = byBinding[(item.ModuleId, item.ToolId)].ToArray();
                if (candidates.Length != 1)
                {
                    findings.Add(candidates.Length == 0 ? "TOOL_EVIDENCE_MISSING" : "CONFLICTING_TOOL_EVIDENCE");
                    continue;
                }
                var receipt = candidates[0];
                var valid = true;
                void Deny(string code) { findings.Add(code); valid = false; }
                if (receipt.Version != item.Version || receipt.ArtifactSha256 != item.ArtifactSha256)
                    Deny("TOOL_ARTIFACT_BINDING_MISMATCH");
                if (receipt.Environment != "TRAINING_ISOLATED")
                    Deny("ISOLATED_DECLARATION_REQUIRED");
                if (receipt.Revoked)
                    Deny("TOOL_EVIDENCE_REVOKED");
                if (receipt.ObservedUtc == default || receipt.ReviewedUtc == default ||
                    receipt.ValidUntilUtc == default || receipt.ObservedUtc > receipt.ReviewedUtc ||
                    receipt.ReviewedUtc > asOf || receipt.ValidUntilUtc <= asOf ||
                    receipt.ValidUntilUtc - receipt.ReviewedUtc > MaxValidity)
                    Deny("TOOL_EVIDENCE_TIME_INVALID_OR_EXPIRED");
                if (reused.Contains(receipt.SourceEvidenceSha256))
                    Deny("TOOL_EVIDENCE_REUSED");
                if (valid)
                    covered++;
            }
            coverage.Add(new(module, required.Length, covered, Array.AsReadOnly(findings.ToArray())));
        }

        var full = coverage.Count(x => x.RequiredToolCount > 0 && x.CoveredToolCount == x.RequiredToolCount &&
            x.Findings.Count == 0);
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_COMPETENCY_TOOL_INVENTORY_V1", request.MemberId, request.Role,
            request.PlanId, AsOfUtc = asOf, request.SyntheticMode, MaxValidityTicks = MaxValidity.Ticks,
            CanonicalModules = modules.Order(StringComparer.Ordinal), Requirements = orderedBindings,
            Evidence = normalized
        })));
        return new(full == modules.Count ? "SYNTHETIC_TOOL_DOCUMENTARY_COVERAGE_ONLY" :
            "INCOMPLETE_SYNTHETIC_TOOL_INVENTORY", modules.Count, full, declared.Length,
            coverage.Sum(x => x.CoveredToolCount), coverage.AsReadOnly(), digest);
    }

    private static bool FictionalId(string? value) => value is { Length: > 10 and <= 80 } &&
        value.StartsWith("synthetic-", StringComparison.Ordinal) && RacTreasuryPlanning.ValidId(value);
    private static bool ValidVersion(string? value) => value is { Length: > 0 and <= 40 } &&
        value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '-' or '_');
    private static bool Digest(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= 'A' and <= 'F' or >= '0' and <= '9');

    private static T[] Snapshot<T>(IReadOnlyList<T> source)
    {
        var count = source.Count;
        if (count < 0 || count > MaxBindings)
            throw new ArgumentException("Invalid synthetic inventory dimensions.");
        var result = new T[count];
        try
        {
            for (var i = 0; i < count; i++)
                result[i] = source[i];
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ArgumentException("Declared evidence population changed.");
        }
        catch (IndexOutOfRangeException)
        {
            throw new ArgumentException("Declared evidence population changed.");
        }
        if (source.Count != count)
            throw new ArgumentException("Declared evidence population changed.");
        return result;
    }
}
