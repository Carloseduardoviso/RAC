using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;

namespace RAC.Infrastructure;

/// <summary>Read-only local checklist adapter for the existing Ana advisory flow.
/// A shared gateway supplies transport, model pinning and single-flight capacity.
/// No source text, identifiers, reasons, account data or credentials enter the prompt.
/// No generated text becomes a command, report, approval or financial recommendation.
/// </summary>
public sealed class RacLocalAdvisoryService
{
    private const string PromptVersion = "ana-review-checklist-v1";
    private static readonly HashSet<string> AllowedFocus = new(StringComparer.Ordinal)
    {
        "VERIFY_SOURCE_INTEGRITY", "VERIFY_RECONCILIATION", "VERIFY_ASSUMPTIONS", "VERIFY_EVIDENCE_FRESHNESS"
    };
    private readonly RacLocalOllamaGateway gateway;
    private readonly string model;
    private readonly TimeProvider clock;

    public sealed record LocalReceipt(RacPromptClaimReview.Manifest Manifest, string ManifestSha256,
        string ResponseSha256, DateTimeOffset ProducedUtc, string ModelTag, int PromptTokens, int OutputTokens);

    public sealed record Result(string Status, string DeterministicStatus, string AdvisorySha256,
        IReadOnlyList<string> ReviewFocus, LocalReceipt? Receipt, string? GatewayStatus)
    {
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
        public bool PromptActivationAuthorized => false;
        public bool SemanticTruthVerified => false;
        public bool IndependentReviewVerified => false;
        public int ExternalTokens => 0;
    }

    public RacLocalAdvisoryService(RacLocalOllamaGateway gateway, string model, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        this.gateway = gateway;
        this.model = model;
        this.clock = clock ?? TimeProvider.System;
    }

    public async Task<Result> ReviewAsync(IReadOnlyList<Guid> taskIds, IReadOnlyList<RacAgentMessage> messages,
        TimeSpan maxAge, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(taskIds);
        ArgumentNullException.ThrowIfNull(messages);
        var frozen = clock.GetUtcNow().ToUniversalTime();
        if (frozen == default || taskIds.Count is < 1 or > 100 || taskIds.Contains(Guid.Empty) ||
            messages.Count > 10000 || messages.Any(x => x is null) ||
            maxAge <= TimeSpan.Zero || maxAge > TimeSpan.FromDays(1))
            throw new ArgumentException("Invalid local advisory evidence boundary.");
        var ids = taskIds.Distinct().ToHashSet();
        // Scope by authorized route and time FIRST, independently of payload validity.
        // Otherwise a malformed current risk notice or conflicting report could disappear
        // beside an apparently complete valid batch and permit inference.
        var relevant = messages.Where(m => ids.Contains(m.CorrelationId) && m.Recipient == "ana" &&
            ((m.Kind == RacMessageKind.Report && (m.Sender is "rebeca" or "carlos" or "lucas")) ||
             (m.Kind == RacMessageKind.RiskNotice && m.Sender == "carlos")) &&
            m.CreatedUtc <= frozen && frozen - m.CreatedUtc <= maxAge).ToArray();

        if (relevant.Any(m => !ValidCurrentEvidence(m)))
        {
            // Fail closed without ever sending a prompt. A current explicit Carlos risk
            // notice retains precedence even if malformed; a separate valid risk signal
            // also survives this rejection. The hash binds the diagnostic, not a full
            // advisory/evidence manifest, and contains no malformed payload or IDs.
            var validSubset = relevant.Where(ValidCurrentEvidence)
                .Select(x => x with { CreatedUtc = x.CreatedUtc.ToUniversalTime() }).Distinct().ToArray();
            var riskRequired = relevant.Any(m => m.Kind == RacMessageKind.RiskNotice && m.Sender == "carlos") ||
                RacAnaAdvisory.Summarize(RacAnaEvidenceBatch.Review(ids, validSubset, frozen, maxAge)).Status ==
                "RISK_REVIEW_REQUIRED";
            var blocked = new RacAnaAdvisoryResult(riskRequired ? "RISK_REVIEW_REQUIRED" : "INCOMPLETE_REVIEW",
                ["MALFORMED_CURRENT_EVIDENCE"], []);
            return new("MALFORMED_CURRENT_EVIDENCE", blocked.Status, RacAnaAdvisoryFingerprint.Compute(blocked),
                [], null, null);
        }

        // Exact duplicates are idempotent; no raw source data crosses to the model.
        var scoped = relevant.Select(x => x with { CreatedUtc = x.CreatedUtc.ToUniversalTime() }).Distinct().ToArray();
        var reviews = RacAnaEvidenceBatch.Review(ids, scoped, frozen, maxAge);
        var advisory = RacAnaAdvisory.Summarize(reviews);
        var advisoryHash = RacAnaAdvisoryFingerprint.Compute(advisory);
        Result Deny(string status, string? gatewayStatus = null) =>
            new(status, advisory.Status, advisoryHash, [], null, gatewayStatus);

        // The existing deterministic decision always wins. A complete-looking plain-text
        // report is not enough for local checklist generation: require typed envelopes
        // from Rebeca/Carlos, the expected separate report from Lucas, and no duplicate IDs.
        if (advisory.Status != "HUMAN_REVIEW_REQUIRED")
            return Deny("DETERMINISTIC_BLOCKED");
        if (scoped.GroupBy(x => x.Id).Any(x => x.Count() != 1) ||
            reviews.Any(x => !StructuredHumanReview(x)))
            return Deny("STRUCTURED_EVIDENCE_REQUIRED");
        if (cancellationToken.IsCancellationRequested)
            return Deny("CANCELLED");

        var modelDigest = gateway.GetApprovedModelDigest(model);
        if (modelDigest is null)
            return Deny("LOCAL_MODEL_DENIED");

        // Only invariant counts and an opaque canonical advisory hash are derived from evidence.
        // No arbitrary source text, reason, identifiers or model-supplied instruction is interpolated.
        var prompt =
            "Suggest only a checklist for independent human review. Do not propose actions, trades, commands, or claims.\n" +
            "Return exactly a JSON object with keys advisory_sha256 and focus; echo the hash exactly. " +
            "Focus must be an array of 1 to 3 distinct codes from VERIFY_SOURCE_INTEGRITY, VERIFY_RECONCILIATION, " +
            "VERIFY_ASSUMPTIONS, VERIFY_EVIDENCE_FRESHNESS. No additional text or fields.\n" +
            FormattableString.Invariant($"advisory_sha256={advisoryHash}\ndeterministic_status=HUMAN_REVIEW_REQUIRED\nreview_count={reviews.Count}\nevidence_count={advisory.EvidenceIds.Count}");

        var windowEnd = frozen.AddMinutes(2);
        var manifest = new RacPromptClaimReview.Manifest(
            "ana-review-" + advisoryHash.ToLowerInvariant(), PromptVersion, Hash(prompt),
            "local-ollama-" + Hash(model).ToLowerInvariant(), modelDigest.ToUpperInvariant(),
            "ana-advisory-adapter", frozen, windowEnd,
            Array.AsReadOnly(new[] { new RacPromptClaimReview.Source("ana-advisory-summary", advisoryHash, frozen) }));
        var manifestHash = RacPromptClaimReview.CreateManifestHash(manifest);

        var completion = await gateway.GenerateAsync(model, prompt, cancellationToken);
        if (completion.Status != "SUCCESS")
            return Deny("LOCAL_INFERENCE_UNAVAILABLE", completion.Status);
        if (cancellationToken.IsCancellationRequested)
            return Deny("CANCELLED", completion.Status);

        var produced = clock.GetUtcNow().ToUniversalTime();
        if (produced <= frozen || produced > windowEnd)
            return Deny("LOCAL_RESPONSE_TIME_INVALID", completion.Status);

        if (completion.Model != model || completion.ModelDigest != modelDigest ||
            completion.PromptTokens is null || completion.OutputTokens is null ||
            completion.Text is null || !TryChecklist(completion.Text, advisoryHash, out var checklist))
            return Deny("LOCAL_RESPONSE_REJECTED", completion.Status);

        // Retain only manifest-bound receipt hashes and allowlisted checklist codes.
        // A checklist is not a claim inventory or independent review; do not call
        // RacPromptClaimReview.Assess with invented claims or reviews.
        var receipt = new LocalReceipt(manifest, manifestHash, Hash(completion.Text), produced, model,
            completion.PromptTokens.Value, completion.OutputTokens.Value);
        return new("LOCAL_REVIEW_CHECKLIST", advisory.Status, advisoryHash, checklist, receipt, completion.Status);
    }

    private static bool ValidCurrentEvidence(RacAgentMessage message) =>
        message.Id != Guid.Empty && !string.IsNullOrWhiteSpace(message.Content) && message.Content.Length <= 4096;

    private static bool StructuredHumanReview(RacAnaReportReviewResult review)
    {
        if (review.RiskNoticePresent || review.Missing.Count != 0 || review.Conflicting.Count != 0 ||
            review.Evidence.Count != 3 || review.MarketReports.Count != 1 || review.FinancialReports.Count != 1 ||
            review.MarketReports[0].Status != "HUMAN_REVIEW_REQUIRED" ||
            review.FinancialReports[0].Status != "HUMAN_REVIEW_REQUIRED")
            return false;

        foreach (var message in review.Evidence.Where(x => x.Sender is "rebeca" or "carlos"))
        {
            try
            {
                using var document = JsonDocument.Parse(message.Content, new JsonDocumentOptions { MaxDepth = 16 });
                if (!UniqueObject(document.RootElement))
                    return false;
            }
            catch (JsonException) { return false; }
        }
        return true;
    }

    private static bool TryChecklist(string response, string advisoryHash, out IReadOnlyList<string> checklist)
    {
        checklist = [];
        if (response.Length > 4096 || Encoding.UTF8.GetByteCount(response) > 4096)
            return false;
        try
        {
            using var document = JsonDocument.Parse(response, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (!UniqueObject(root) || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("advisory_sha256", out var hash) || hash.ValueKind != JsonValueKind.String ||
                hash.GetString() != advisoryHash || !root.TryGetProperty("focus", out var focus) ||
                focus.ValueKind != JsonValueKind.Array || focus.GetArrayLength() is < 1 or > 3)
                return false;
            var codes = new List<string>();
            foreach (var item in focus.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } code ||
                    !AllowedFocus.Contains(code) || codes.Contains(code, StringComparer.Ordinal))
                    return false;
                codes.Add(code);
            }
            checklist = Array.AsReadOnly(codes.ToArray());
            return true;
        }
        catch (JsonException) { return false; }
    }

    private static bool UniqueObject(JsonElement element) => element.ValueKind == JsonValueKind.Object &&
        element.EnumerateObject().Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() ==
        element.EnumerateObject().Count();

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
