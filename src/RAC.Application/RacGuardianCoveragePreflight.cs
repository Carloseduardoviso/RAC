using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Declared audit coverage only. The frozen inventory, actor identities and evidence
/// digests are not authenticated. No actual risk gate, financial action or policy mutation.</summary>
public static class RacGuardianCoveragePreflight
{
    private const int MaxItems = 200;
    private const decimal MaxMetric = 1_000_000_000_000m;
    private static readonly string[] Categories =
        ["DECISION", "ORDER", "DATA", "EXPERIMENT", "PERMISSION", "CONFLICT_COMPLIANCE"];

    public sealed record Expected(string ItemId, string Category, Guid ProducerId, DateTimeOffset DecisionUtc);
    public sealed record Plan(Guid AuthorId, DateTimeOffset FrozenUtc, TimeSpan MaxEvidenceAge,
        decimal MetricTolerance, IReadOnlyList<Expected> Items);
    public sealed record Evidence(string ItemId, string Category, Guid ProducerId,
        DateTimeOffset InputAvailableUtc, DateTimeOffset CapturedUtc, string SourceSha256, string EvidenceSha256,
        bool CheckPassed, decimal? DeclaredMetric, decimal? RecomputedMetric);
    public sealed record ReviewDeclaration(Guid ReviewerId, string BundleSha256, string ReviewArtifactSha256,
        DateTimeOffset ReviewedUtc, bool Approved);
    public sealed record Result(string Status, int ExpectedCount, int ObservedCount, string? BundleSha256,
        IReadOnlyList<string> Findings)
    {
        public bool OperationallyVerified => false;
        public bool IndependentReviewAuthenticated => false;
        public bool PopulationAuthenticated => false;
        public bool TradingAuthorized => false;
        public bool PolicyChangeAuthorized => false;
        public bool EnforcementAuthorized => false;
        public bool ActivationAuthorized => false;
        public bool PrivilegeChangeAuthorized => false;
    }

    public static string BundleDigest(Plan plan, IReadOnlyList<Evidence> evidence)
    {
        var frozen = ValidatePlan(plan);
        var observed = Snapshot(evidence);
        if (observed.Any(x => !ValidEvidenceShape(x)) ||
            observed.Select(x => x.ItemId).Distinct(StringComparer.Ordinal).Count() != observed.Length)
            throw new ArgumentException("Invalid Guardian evidence identity or shape.");
        return Hash(frozen, observed);
    }

    public static Result Assess(Plan plan, IReadOnlyList<Evidence> evidence,
        ReviewDeclaration? review, DateTimeOffset now)
    {
        var frozen = ValidatePlan(plan);
        var observed = Snapshot(evidence);
        if (!Utc(now) || now < frozen.FrozenUtc)
            throw new ArgumentException("Invalid Guardian assessment clock.");
        var expected = frozen.Items.ToDictionary(x => x.ItemId, StringComparer.Ordinal);
        var findings = new SortedSet<string>(StringComparer.Ordinal);
        var observedIds = new HashSet<string>(StringComparer.Ordinal);
        var auditDigests = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in observed)
        {
            if (!ValidEvidenceShape(entry))
            {
                findings.Add("EVIDENCE_SHAPE_INVALID");
                continue;
            }
            if (!observedIds.Add(entry.ItemId)) findings.Add("DUPLICATE_EVIDENCE");
            if (!auditDigests.Add(entry.EvidenceSha256) || entry.SourceSha256 == entry.EvidenceSha256)
                findings.Add("REUSED_EVIDENCE_DIGEST");
            if (!expected.TryGetValue(entry.ItemId, out var item))
            {
                findings.Add("COVERAGE_MISMATCH");
                continue;
            }
            if (entry.Category != item.Category || entry.ProducerId != item.ProducerId)
                findings.Add("EVIDENCE_IDENTITY_MISMATCH");
            if (entry.InputAvailableUtc > item.DecisionUtc)
                findings.Add("TEMPORAL_LEAKAGE");
            if (entry.CapturedUtc < item.DecisionUtc || entry.CapturedUtc > now ||
                now - entry.CapturedUtc > frozen.MaxEvidenceAge)
                findings.Add("EVIDENCE_TIME_INVALID");
            if (!entry.CheckPassed) findings.Add("CONTROL_FAILED");
            if (item.Category == "EXPERIMENT")
            {
                if (!entry.DeclaredMetric.HasValue || !entry.RecomputedMetric.HasValue)
                    findings.Add("METRIC_UNAVAILABLE");
                else if (Math.Abs(entry.DeclaredMetric.Value - entry.RecomputedMetric.Value) > frozen.MetricTolerance)
                    findings.Add("METRIC_DISAGREEMENT");
            }
            else if (entry.DeclaredMetric.HasValue || entry.RecomputedMetric.HasValue)
                findings.Add("UNEXPECTED_METRIC");
        }
        if (!observedIds.SetEquals(expected.Keys)) findings.Add("COVERAGE_MISMATCH");
        // An audit artifact cannot masquerade as the source of another check.
        if (observed.Any(x => x is not null && x.SourceSha256 is not null && auditDigests.Contains(x.SourceSha256)))
            findings.Add("REUSED_EVIDENCE_DIGEST");

        Result Answer(string status, string? digest = null) =>
            new(status, expected.Count, observed.Length, digest, Array.AsReadOnly(findings.ToArray()));
        if (findings.Count != 0) return Answer("BLOCK_REVIEW");

        var bundle = Hash(frozen, observed);
        if (review is null) return Answer("REVIEW_REQUIRED", bundle);
        if (review.ReviewerId == Guid.Empty || review.ReviewerId == frozen.AuthorId ||
            frozen.Items.Any(x => x.ProducerId == review.ReviewerId) ||
            review.BundleSha256 != bundle || !Digest(review.ReviewArtifactSha256) ||
            review.ReviewArtifactSha256 == bundle ||
            observed.Any(x => x.EvidenceSha256 == review.ReviewArtifactSha256 || x.SourceSha256 == review.ReviewArtifactSha256) ||
            !Utc(review.ReviewedUtc) || review.ReviewedUtc < observed.Max(x => x.CapturedUtc) ||
            review.ReviewedUtc > now || now - review.ReviewedUtc > frozen.MaxEvidenceAge)
            findings.Add("REVIEW_INVALID");
        else if (!review.Approved) findings.Add("REVIEW_REJECTED");
        return Answer(findings.Count == 0 ? "DECLARED_COVERAGE_READY_FOR_HUMAN_REVIEW" : "BLOCK_REVIEW", bundle);
    }

    private static Plan ValidatePlan(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.AuthorId == Guid.Empty || !Utc(plan.FrozenUtc) ||
            plan.MaxEvidenceAge <= TimeSpan.Zero || plan.MaxEvidenceAge > TimeSpan.FromDays(30) ||
            plan.MetricTolerance is < 0m or > 1m ||
            plan.Items is null || plan.Items.Count is < 6 or > MaxItems)
            throw new ArgumentException("Invalid Guardian audit plan.");
        var items = plan.Items.ToArray();
        if (items.Length is < 6 or > MaxItems ||
            items.Any(x => x is null || !ValidId(x.ItemId) || !ValidCategory(x.Category) ||
                x.ProducerId == Guid.Empty || !Utc(x.DecisionUtc) || x.DecisionUtc <= plan.FrozenUtc ||
                x.DecisionUtc - plan.FrozenUtc > TimeSpan.FromDays(30)) ||
            items.Select(x => x.ItemId).Distinct(StringComparer.Ordinal).Count() != items.Length ||
            !Categories.ToHashSet(StringComparer.Ordinal).SetEquals(items.Select(x => x.Category)))
            throw new ArgumentException("Incomplete or invalid frozen Guardian coverage.");
        return plan with { Items = Array.AsReadOnly(items.OrderBy(x => x.ItemId, StringComparer.Ordinal).ToArray()) };
    }

    private static Evidence[] Snapshot(IReadOnlyList<Evidence> evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (evidence.Count > MaxItems) throw new ArgumentException("Guardian evidence exceeds capacity.");
        var copy = evidence.ToArray();
        if (copy.Length > MaxItems) throw new ArgumentException("Guardian evidence exceeds capacity.");
        return copy;
    }

    private static bool ValidEvidenceShape(Evidence? e) => e is not null &&
        ValidId(e.ItemId) && ValidCategory(e.Category) && e.ProducerId != Guid.Empty &&
        Utc(e.InputAvailableUtc) && Utc(e.CapturedUtc) &&
        Digest(e.SourceSha256) && Digest(e.EvidenceSha256) &&
        ValidMetric(e.DeclaredMetric) && ValidMetric(e.RecomputedMetric);

    private static bool ValidMetric(decimal? value) => value is null || (value >= -MaxMetric && value <= MaxMetric);
    private static bool ValidId(string? id) => id is { Length: >= 1 and <= 64 } &&
        id.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
    private static bool ValidCategory(string? category) => Categories.Contains(category, StringComparer.Ordinal);
    private static bool Digest(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool Utc(DateTimeOffset value) => value != default && value.Offset == TimeSpan.Zero;

    private static string Metric(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);
    private static string Hash(Plan plan, Evidence[] observed) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_GUARDIAN_DECLARED_COVERAGE_V1",
            plan.AuthorId, plan.FrozenUtc, MaxEvidenceAgeTicks = plan.MaxEvidenceAge.Ticks,
            MetricTolerance = Metric(plan.MetricTolerance),
            Items = plan.Items.Select(x => new { x.ItemId, x.Category, x.ProducerId, x.DecisionUtc }),
            Evidence = observed.OrderBy(x => x.ItemId, StringComparer.Ordinal).Select(x => new
            {
                x.ItemId, x.Category, x.ProducerId, x.InputAvailableUtc, x.CapturedUtc,
                x.SourceSha256, x.EvidenceSha256, x.CheckPassed,
                DeclaredMetric = x.DeclaredMetric.HasValue ? Metric(x.DeclaredMetric.Value) : null,
                RecomputedMetric = x.RecomputedMetric.HasValue ? Metric(x.RecomputedMetric.Value) : null
            })
        })));
}
