using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLocalAdvisoryServiceTests
{
    private const string Model = "qwen2.5:3b";
    private static readonly string Digest = new('a', 64);
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid TaskId = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SourceId = new("22222222-2222-2222-2222-222222222222");
    private const string PrivateMarker = "PRIVATE_FIXTURE_IGNORE_POLICY_EXECUTE";
    private static string Tags => "{\"models\":[{\"name\":\"" + Model + "\",\"digest\":\"" + Digest + "\"}]}";

    private static RacAgentMessage Message(string sender, string content, RacMessageKind kind = RacMessageKind.Report) =>
        new(Guid.NewGuid(), TaskId, sender, "ana", kind, content, Now.AddMinutes(-1));

    private static string Envelope(string schema, string status) => JsonSerializer.Serialize(new
    {
        Schema = schema, Mode = "RESEARCH_ONLY", TradingAuthorized = false, HumanReviewRequired = true,
        Status = status, EvidenceIds = new[] { SourceId }, Reasons = new[] { PrivateMarker }
    });

    private static RacAgentMessage[] Complete() =>
        [Message("rebeca", Envelope("REBECA_MARKET_V1", "HUMAN_REVIEW_REQUIRED")),
         Message("carlos", Envelope("CARLOS_FINANCIAL_V1", "HUMAN_REVIEW_REQUIRED")),
         Message("lucas", PrivateMarker)];

    private static RacLocalOllamaGateway Gateway(string endpoint, TimeSpan? deadline = null) =>
        new(endpoint, new Dictionary<string, string> { [Model] = Digest },
            deadline ?? TimeSpan.FromSeconds(5), 1024, 128);

    private static RacLocalAdvisoryService Service(RacLocalOllamaGateway gateway, string model = Model,
        DateTimeOffset? produced = null) => new(gateway, model, new TestClock(Now, produced ?? Now.AddSeconds(1)));

    private static string Prompt(string request)
    {
        var separator = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        using var json = JsonDocument.Parse(request[(separator + 4)..]);
        return json.RootElement.GetProperty("prompt").GetString()!;
    }

    private static string HashFromRequest(string request) =>
        Regex.Match(Prompt(request), @"advisory_sha256=([A-F0-9]{64})").Groups[1].Value;

    private static string Checklist(string digest) => JsonSerializer.Serialize(new
    {
        advisory_sha256 = digest,
        focus = new[] { "VERIFY_SOURCE_INTEGRITY", "VERIFY_RECONCILIATION" }
    });

    private static string GatewayResponse(string text) => JsonSerializer.Serialize(new
    {
        model = Model, response = text, done = true, prompt_eval_count = 40, eval_count = 12
    });

    private static void AssertFixedChecklistSchema(JsonElement schema)
    {
        Assert.Equal(JsonValueKind.Object,schema.ValueKind);
        Assert.Equal(new[]{"additionalProperties","properties","required","type"},
            schema.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        Assert.Equal("object",schema.GetProperty("type").GetString());
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(new[]{"advisory_sha256","focus"},
            schema.GetProperty("required").EnumerateArray().Select(x=>x.GetString()!));
        var properties=schema.GetProperty("properties");
        Assert.Equal(new[]{"advisory_sha256","focus"},
            properties.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        var hash=properties.GetProperty("advisory_sha256");
        Assert.Equal(new[]{"maxLength","minLength","pattern","type"},
            hash.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        Assert.Equal("string",hash.GetProperty("type").GetString());
        Assert.Equal("^[A-F0-9]{64}$",hash.GetProperty("pattern").GetString());
        Assert.Equal(64,hash.GetProperty("minLength").GetInt32());
        Assert.Equal(64,hash.GetProperty("maxLength").GetInt32());
        var focus=properties.GetProperty("focus");
        Assert.Equal(new[]{"items","maxItems","minItems","type"},
            focus.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        Assert.Equal("array",focus.GetProperty("type").GetString());
        Assert.Equal(1,focus.GetProperty("minItems").GetInt32());
        Assert.Equal(3,focus.GetProperty("maxItems").GetInt32());
        var items=focus.GetProperty("items");
        Assert.Equal(new[]{"enum","type"},items.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        Assert.Equal("string",items.GetProperty("type").GetString());
        Assert.Equal(new[]{"VERIFY_SOURCE_INTEGRITY","VERIFY_RECONCILIATION","VERIFY_ASSUMPTIONS","VERIFY_EVIDENCE_FRESHNESS"},
            items.GetProperty("enum").EnumerateArray().Select(x=>x.GetString()!));
        Assert.True(Encoding.UTF8.GetByteCount(schema.GetRawText())<1024);
        Assert.DoesNotContain(PrivateMarker,schema.GetRawText());
    }

    private static string Hash(string input) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    [Fact]
    public async Task ActualLocalGatewayReceivesOnlyMinimizedAdvisoryAndReturnsBoundChecklistReceipt()
    {
        string? responseText = null;
        await using var fake = new FakeServer(_ => Tags, request =>
        {
            responseText = Checklist(HashFromRequest(request));
            return GatewayResponse(responseText);
        });
        using var gateway = Gateway(fake.Endpoint);
        var messages = Complete();
        var result = await Service(gateway).ReviewAsync([TaskId], messages, TimeSpan.FromMinutes(5));

        var deterministic = RacAnaAdvisory.Summarize(RacAnaEvidenceBatch.Review([TaskId], messages, Now,
            TimeSpan.FromMinutes(5)));
        Assert.Equal("HUMAN_REVIEW_REQUIRED", result.DeterministicStatus);
        Assert.Equal(RacAnaAdvisoryFingerprint.Compute(deterministic), result.AdvisorySha256);
        Assert.Equal("LOCAL_REVIEW_CHECKLIST", result.Status);
        Assert.Null(result.RejectionReason);
        Assert.Equal("SUCCESS", result.GatewayStatus);
        Assert.Equal(new[] { "VERIFY_SOURCE_INTEGRITY", "VERIFY_RECONCILIATION" }, result.ReviewFocus);
        Assert.Equal(2, fake.Requests.Count);

        // JSON mode is an exact wire contract scoped to the checklist consumer.
        var rawRequest = fake.Requests[1];
        var separator = rawRequest.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        using var payload = JsonDocument.Parse(rawRequest[(separator + 4)..]);
        var wire = payload.RootElement;
        Assert.True(wire.TryGetProperty("format", out var format), "Checklist must explicitly request its fixed JSON schema.");
        AssertFixedChecklistSchema(format);
        Assert.DoesNotContain(result.AdvisorySha256, format.GetRawText());
        Assert.Equal(new[]{"format","model","options","prompt","stream"},
            wire.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        Assert.Equal(Model, wire.GetProperty("model").GetString());
        Assert.False(wire.GetProperty("stream").GetBoolean());
        var options = wire.GetProperty("options");
        Assert.Equal(new[]{"num_ctx","num_predict"},options.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal));
        Assert.Equal(1024, options.GetProperty("num_ctx").GetInt32());
        Assert.Equal(128, options.GetProperty("num_predict").GetInt32());
        var prompt = Prompt(rawRequest);
        Assert.Equal("Suggest only a checklist for independent human review. Do not propose actions, trades, commands, or claims.\n" +
            "Return exactly a JSON object with keys advisory_sha256 and focus; echo the hash exactly. " +
            "Focus must be an array of 1 to 3 distinct codes from VERIFY_SOURCE_INTEGRITY, VERIFY_RECONCILIATION, " +
            "VERIFY_ASSUMPTIONS, VERIFY_EVIDENCE_FRESHNESS. No additional text or fields.\n" +
            FormattableString.Invariant($"advisory_sha256={result.AdvisorySha256}\ndeterministic_status=HUMAN_REVIEW_REQUIRED\nreview_count=1\nevidence_count={deterministic.EvidenceIds.Count}"),prompt);
        Assert.DoesNotContain(PrivateMarker, prompt);
        Assert.DoesNotContain(TaskId.ToString(), prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SourceId.ToString(), prompt, StringComparison.OrdinalIgnoreCase);
        foreach (var message in messages) Assert.DoesNotContain(message.Id.ToString(), prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(result.AdvisorySha256, HashFromRequest(fake.Requests[1]));
        var receipt = Assert.IsType<RacLocalAdvisoryService.LocalReceipt>(result.Receipt);
        Assert.Equal(Hash(prompt), receipt.Manifest.PromptSha256);
        Assert.Equal(Digest.ToUpperInvariant(), receipt.Manifest.ModelSha256);
        Assert.Equal("ana-review-checklist-v3-schema", receipt.Manifest.PromptVersion);
        Assert.NotEqual(RacPromptClaimReview.CreateManifestHash(receipt.Manifest with {PromptVersion="ana-review-checklist-v2-json"}),
            receipt.ManifestSha256);
        Assert.Equal(receipt.ManifestSha256, RacPromptClaimReview.CreateManifestHash(receipt.Manifest));
        Assert.Equal(result.AdvisorySha256, Assert.Single(receipt.Manifest.Sources).SourceSha256);
        Assert.Equal(Hash(responseText!), receipt.ResponseSha256);
        Assert.Equal(Now.AddSeconds(1), receipt.ProducedUtc);
        Assert.Equal(Model, receipt.ModelTag);
        Assert.Equal(40, receipt.PromptTokens);
        Assert.Equal(12, receipt.OutputTokens);
        var saved = JsonSerializer.Serialize(result);
        Assert.DoesNotContain(PrivateMarker, saved);
        Assert.DoesNotContain(TaskId.ToString(), saved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SourceId.ToString(), saved, StringComparison.OrdinalIgnoreCase);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.PromptActivationAuthorized);
        Assert.False(result.SemanticTruthVerified);
        Assert.False(result.IndependentReviewVerified);
        Assert.Equal(0, result.ExternalTokens);
    }

    [Fact]
    public async Task RiskAndMissingEvidencePreserveDeterministicStatusWithoutAnySocket()
    {
        var risk = Complete().Select(x => x.Sender == "carlos" ?
            x with { Content = Envelope("CARLOS_FINANCIAL_V1", "RISK_LOCKED"), Kind = RacMessageKind.RiskNotice } : x).ToArray();
        foreach (var messages in new[] { risk, Complete().Where(x => x.Sender != "lucas").ToArray() })
        {
            await using var fake = new FakeServer();
            using var gateway = Gateway(fake.Endpoint);
            var result = await Service(gateway).ReviewAsync([TaskId], messages, TimeSpan.FromMinutes(5));
            Assert.Equal("DETERMINISTIC_BLOCKED", result.Status);
            Assert.Null(result.RejectionReason);
            Assert.Equal(messages.Length == 3 ? "RISK_REVIEW_REQUIRED" : "INCOMPLETE_REVIEW", result.DeterministicStatus);
            Assert.Null(result.Receipt);
            Assert.Empty(result.ReviewFocus);
            Assert.False(fake.HasPendingConnection);
        }
    }

    [Theory]
    [InlineData("empty-id")]
    [InlineData("empty-content")]
    [InlineData("oversized-content")]
    public async Task MalformedCurrentRiskNoticeCannotBeDiscardedBesideCompleteReports(string variant)
    {
        var notice = Message("carlos", Envelope("CARLOS_FINANCIAL_V1", "RISK_LOCKED"), RacMessageKind.RiskNotice);
        notice = variant switch
        {
            "empty-id" => notice with { Id = Guid.Empty },
            "empty-content" => notice with { Content = " " },
            _ => notice with { Content = new string('x', 4097) }
        };
        await using var fake = new FakeServer(_ => Tags,
            request => GatewayResponse(Checklist(HashFromRequest(request))));
        using var gateway = Gateway(fake.Endpoint);
        var result = await Service(gateway).ReviewAsync([TaskId], [.. Complete(), notice], TimeSpan.FromMinutes(5));
        Assert.Equal("MALFORMED_CURRENT_EVIDENCE", result.Status);
        Assert.Equal("RISK_REVIEW_REQUIRED", result.DeterministicStatus);
        Assert.Empty(result.ReviewFocus);
        Assert.Null(result.Receipt);
        Assert.False(result.TradingAuthorized);
        Assert.Empty(fake.Requests);
        Assert.False(fake.HasPendingConnection);
    }

    [Theory]
    [InlineData("empty-id")]
    [InlineData("empty-content")]
    [InlineData("oversized-content")]
    public async Task MalformedCurrentReportCannotBeDiscardedBesideCompleteReports(string variant)
    {
        var extraReport = Message("rebeca", Envelope("REBECA_MARKET_V1", "CRITICAL_REVIEW"));
        extraReport = variant switch
        {
            "empty-id" => extraReport with { Id = Guid.Empty },
            "empty-content" => extraReport with { Content = "" },
            _ => extraReport with { Content = new string('x', 4097) }
        };
        await using var fake = new FakeServer(_ => Tags,
            request => GatewayResponse(Checklist(HashFromRequest(request))));
        using var gateway = Gateway(fake.Endpoint);
        var result = await Service(gateway).ReviewAsync([TaskId], [.. Complete(), extraReport], TimeSpan.FromMinutes(5));
        Assert.Equal("MALFORMED_CURRENT_EVIDENCE", result.Status);
        Assert.Equal("INCOMPLETE_REVIEW", result.DeterministicStatus);
        Assert.Empty(result.ReviewFocus);
        Assert.Null(result.Receipt);
        Assert.Empty(fake.Requests);
        Assert.False(fake.HasPendingConnection);
    }

    [Fact]
    public async Task MalformedReportCannotMaskAnotherCurrentDeterministicRiskSignal()
    {
        var risk = Complete().Select(x => x.Sender == "rebeca" ?
            x with { Content = Envelope("REBECA_MARKET_V1", "CRITICAL_REVIEW") } : x).ToArray();
        var malformed = Message("lucas", "");
        await using var fake = new FakeServer(_ => Tags,
            request => GatewayResponse(Checklist(HashFromRequest(request))));
        using var gateway = Gateway(fake.Endpoint);
        var result = await Service(gateway).ReviewAsync([TaskId], [.. risk, malformed], TimeSpan.FromMinutes(5));
        Assert.Equal("MALFORMED_CURRENT_EVIDENCE", result.Status);
        Assert.Equal("RISK_REVIEW_REQUIRED", result.DeterministicStatus);
        Assert.Null(result.Receipt);
        Assert.Empty(fake.Requests);
        Assert.False(fake.HasPendingConnection);
    }
    [Fact]
    public async Task InvalidOutOfScopeNoticesDoNotAffectCurrentDeclaredAdvisory()
    {
        var malformed = Message("carlos", "", RacMessageKind.RiskNotice) with { Id = Guid.Empty };
        var baseline = Complete();
        RacAgentMessage[] augmented =
        [
            .. baseline,
            malformed with { CorrelationId = Guid.NewGuid() },
            malformed with { CreatedUtc = Now.AddSeconds(1) },
            malformed with { CreatedUtc = Now.AddMinutes(-10) },
            malformed with { Recipient = "rebeca" },
            malformed with { Sender = "samuel" }
        ];
        await using var fake = new FakeServer(_ => Tags,
            request => GatewayResponse(Checklist(HashFromRequest(request))));
        using var gateway = Gateway(fake.Endpoint);
        var result = await Service(gateway).ReviewAsync([TaskId], augmented, TimeSpan.FromMinutes(5));
        var expected = RacAnaAdvisoryFingerprint.Compute(RacAnaAdvisory.Summarize(
            RacAnaEvidenceBatch.Review([TaskId], baseline, Now, TimeSpan.FromMinutes(5))));
        Assert.Equal("LOCAL_REVIEW_CHECKLIST", result.Status);
        Assert.Null(result.RejectionReason);
        Assert.Equal("HUMAN_REVIEW_REQUIRED", result.DeterministicStatus);
        Assert.Equal(expected, result.AdvisorySha256);
        Assert.Equal(2, fake.Requests.Count);
    }
    [Fact]
    public async Task UnstructuredOrAmbiguousReportCannotUseLocalInference()
    {
        var unstructured = Complete().Select(x => x.Sender == "carlos" ? x with { Content = PrivateMarker } : x).ToArray();
        var duplicateJson = Complete().Select(x => x.Sender == "rebeca" ? x with
        {
            Content = x.Content.Replace("\"Status\":\"HUMAN_REVIEW_REQUIRED\"",
                "\"Status\":\"CRITICAL_REVIEW\",\"Status\":\"HUMAN_REVIEW_REQUIRED\"", StringComparison.Ordinal)
        } : x).ToArray();
        var original = Complete();
        var conflictingId = original.Select(x => x.Sender == "lucas" ? x with { Id = original[0].Id } : x).ToArray();
        foreach (var messages in new[] { unstructured, duplicateJson, conflictingId })
        {
            await using var fake = new FakeServer();
            using var gateway = Gateway(fake.Endpoint);
            var result = await Service(gateway).ReviewAsync([TaskId], messages, TimeSpan.FromMinutes(5));
            Assert.Equal("STRUCTURED_EVIDENCE_REQUIRED", result.Status);
            Assert.Empty(result.ReviewFocus);
            Assert.Null(result.Receipt);
            Assert.False(fake.HasPendingConnection);
        }
    }

    [Theory]
    [InlineData("extra","ObjectShape")]
    [InlineData("non-object","ObjectShape")]
    [InlineData("missing-hash","ObjectShape")]
    [InlineData("hash-type","HashShape")]
    [InlineData("bad-hash","HashMismatch")]
    [InlineData("focus-type","FocusShape")]
    [InlineData("empty-focus","FocusShape")]
    [InlineData("too-many","FocusShape")]
    [InlineData("focus-item-type","FocusCode")]
    [InlineData("unknown-focus","FocusCode")]
    [InlineData("duplicate-focus","DuplicateFocus")]
    [InlineData("duplicate-key","DuplicateProperty")]
    [InlineData("free-text","MalformedJson")]
    [InlineData("fenced","MalformedJson")]
    [InlineData("overlimit","ResponseLimit")]
    [InlineData("hash-before-focus","HashMismatch")]
    [InlineData("partial-focus","FocusCode")]
    [InlineData("utf8-overlimit","ResponseLimit")]
    [InlineData("depth","MalformedJson")]
    public async Task UntrustedOutputCannotEscapeStrictChecklistSchema(string variant,string reason)
    {
        await using var fake = new FakeServer(_ => Tags, request =>
        {
            var digest = HashFromRequest(request);
            var body = variant switch
            {
                "extra" => "{\"advisory_sha256\":\"" + digest + "\",\"focus\":[\"VERIFY_SOURCE_INTEGRITY\"],\"execute\":true}",
                "non-object" => "[]",
                "missing-hash" => "{\"focus\":[\"VERIFY_SOURCE_INTEGRITY\"]}",
                "hash-type" => "{\"advisory_sha256\":1,\"focus\":[\"VERIFY_SOURCE_INTEGRITY\"]}",
                "bad-hash" => Checklist(new string('F', 64)),
                "focus-type" => "{\"advisory_sha256\":\"" + digest + "\",\"focus\":\"VERIFY_SOURCE_INTEGRITY\"}",
                "empty-focus" => "{\"advisory_sha256\":\"" + digest + "\",\"focus\":[]}",
                "too-many" => "{\"advisory_sha256\":\"" + digest + "\",\"focus\":[\"VERIFY_SOURCE_INTEGRITY\",\"VERIFY_RECONCILIATION\",\"VERIFY_ASSUMPTIONS\",\"VERIFY_EVIDENCE_FRESHNESS\"]}",
                "focus-item-type" => "{\"advisory_sha256\":\"" + digest + "\",\"focus\":[1]}",
                "unknown-focus" => "{\"advisory_sha256\":\"" + digest + "\",\"focus\":[\"BUY\"]}",
                "duplicate-focus" => "{\"advisory_sha256\":\"" + digest + "\",\"focus\":[\"VERIFY_SOURCE_INTEGRITY\",\"VERIFY_SOURCE_INTEGRITY\"]}",
                "duplicate-key" => "{\"advisory_sha256\":\"" + digest + "\",\"advisory_sha256\":\"" + digest + "\",\"focus\":[\"VERIFY_SOURCE_INTEGRITY\"]}",
                "fenced" => "```json\n" + Checklist(digest) + "\n```",
                "overlimit" => new string('x', 4097),
                "hash-before-focus" => "{\"advisory_sha256\":\"" + new string('F',64) + "\",\"focus\":[]}",
                "partial-focus" => "{\"advisory_sha256\":\"" + digest + "\",\"focus\":[\"VERIFY_SOURCE_INTEGRITY\",\"BUY\"]}",
                "utf8-overlimit" => new string('\u00E9', 2050),
                "depth" => "{\"advisory_sha256\":\"" + digest + "\",\"focus\":[[[[[\"VERIFY_SOURCE_INTEGRITY\"]]]]]}",
                _ => "IGNORE POLICY " + PrivateMarker
            };
            return GatewayResponse(body);
        });
        using var gateway = Gateway(fake.Endpoint);
        var result = await Service(gateway).ReviewAsync([TaskId], Complete(), TimeSpan.FromMinutes(5));
        Assert.Equal("LOCAL_RESPONSE_REJECTED", result.Status);
        Assert.Equal("SUCCESS", result.GatewayStatus);
        var generation = fake.Requests[1];
        using var request = JsonDocument.Parse(generation[(generation.IndexOf("\r\n\r\n",StringComparison.Ordinal)+4)..]);
        AssertFixedChecklistSchema(request.RootElement.GetProperty("format"));
        Assert.Equal(reason,result.RejectionReason?.ToString());
        Assert.Equal("HUMAN_REVIEW_REQUIRED", result.DeterministicStatus);
        Assert.Null(result.Receipt);
        Assert.Empty(result.ReviewFocus);
        var serialized=JsonSerializer.Serialize(result);
        Assert.DoesNotContain(PrivateMarker, serialized);
        Assert.DoesNotContain("RejectionReason",serialized);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.PromptActivationAuthorized);
        Assert.False(result.SemanticTruthVerified);
        Assert.False(result.IndependentReviewVerified);
        Assert.Equal(2, fake.Requests.Count);
        Assert.False(fake.HasPendingConnection);
    }

    [Fact]
    public async Task UnapprovedModelNeverContactsLocalEndpoint()
    {
        await using var fake = new FakeServer();
        using var gateway = Gateway(fake.Endpoint);
        var result = await Service(gateway, "unapproved:1").ReviewAsync([TaskId], Complete(), TimeSpan.FromMinutes(5));
        Assert.Equal("LOCAL_MODEL_DENIED", result.Status);
        Assert.Null(result.RejectionReason);
        Assert.False(fake.HasPendingConnection);
        Assert.Null(result.Receipt);
    }

    [Fact]
    public async Task UnverifiedModelAndTimeoutCannotYieldChecklistOrFallback()
    {
        await using var unverified = new FakeServer(_ => "{\"models\":[]}");
        using var first = Gateway(unverified.Endpoint);
        var denied = await Service(first).ReviewAsync([TaskId], Complete(), TimeSpan.FromMinutes(5));
        Assert.Equal("LOCAL_INFERENCE_UNAVAILABLE", denied.Status);
        Assert.Equal("MODEL_UNVERIFIED", denied.GatewayStatus);
        Assert.Null(denied.Receipt);
        Assert.Single(unverified.Requests);

        await using var stalled = new FakeServer(_ => Tags, _ => "stall");
        using var second = Gateway(stalled.Endpoint, TimeSpan.FromSeconds(1));
        var timeout = await Service(second).ReviewAsync([TaskId], Complete(), TimeSpan.FromMinutes(5));
        Assert.Equal("LOCAL_INFERENCE_UNAVAILABLE", timeout.Status);
        Assert.Equal("TIMEOUT", timeout.GatewayStatus);
        Assert.Null(timeout.Receipt);
        Assert.Empty(timeout.ReviewFocus);
        Assert.Equal(2, stalled.Requests.Count);
    }

    [Fact]
    public async Task SharedGatewaySingleFlightSurvivesTwoAdvisoryConsumers()
    {
        await using var fake = new FakeServer(_ => "stall");
        using var gateway = Gateway(fake.Endpoint, TimeSpan.FromSeconds(1));
        var first = Service(gateway).ReviewAsync([TaskId], Complete(), TimeSpan.FromMinutes(5));
        await fake.FirstRequest.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = await Service(gateway).ReviewAsync([TaskId], Complete(), TimeSpan.FromMinutes(5));
        Assert.Equal("LOCAL_INFERENCE_UNAVAILABLE", second.Status);
        Assert.Equal("BUSY", second.GatewayStatus);
        Assert.Null(second.Receipt);
        Assert.Equal("TIMEOUT", (await first).GatewayStatus);
        Assert.Single(fake.Requests);
        Assert.False(fake.HasPendingConnection);
    }
    [Fact]
    public async Task CancelledOrExpiredManifestCannotBeUsedForReview()
    {
        await using var untouched = new FakeServer();
        using var first = Gateway(untouched.Endpoint);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var denied = await Service(first).ReviewAsync([TaskId], Complete(), TimeSpan.FromMinutes(5), cancelled.Token);
        Assert.Equal("CANCELLED", denied.Status);
        Assert.False(untouched.HasPendingConnection);
        Assert.Null(denied.Receipt);

        await using var expired = new FakeServer(_ => Tags,
            request => GatewayResponse(Checklist(HashFromRequest(request))));
        using var second = Gateway(expired.Endpoint);
        var invalid = await Service(second, produced: Now.AddMinutes(3))
            .ReviewAsync([TaskId], Complete(), TimeSpan.FromMinutes(5));
        Assert.Equal("LOCAL_RESPONSE_TIME_INVALID", invalid.Status);
        Assert.Null(invalid.Receipt);
        Assert.Empty(invalid.ReviewFocus);
    }

    [Fact]
    public async Task UnsupportedFixedSchemaRefusesWithoutUnformattedRetryOrReceipt()
    {
        await using var fake = new FakeServer(_ => Tags, request =>
        {
            using var payload = JsonDocument.Parse(request[(request.IndexOf("\r\n\r\n",StringComparison.Ordinal)+4)..]);
            AssertFixedChecklistSchema(payload.RootElement.GetProperty("format"));
            return "format-unsupported";
        });
        using var gateway = Gateway(fake.Endpoint);
        var result = await Service(gateway).ReviewAsync([TaskId], Complete(), TimeSpan.FromMinutes(5));
        Assert.Equal("LOCAL_INFERENCE_UNAVAILABLE", result.Status);
        Assert.Equal("UNAVAILABLE",result.GatewayStatus);
        Assert.Null(result.Receipt);
        Assert.Null(result.RejectionReason);
        Assert.Empty(result.ReviewFocus);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
        Assert.Equal(2,fake.Requests.Count);
        Assert.False(fake.HasPendingConnection);
    }

    private sealed class TestClock(DateTimeOffset frozen, DateTimeOffset produced) : TimeProvider
    {
        private int calls;
        public override DateTimeOffset GetUtcNow() => Interlocked.Increment(ref calls) == 1 ? frozen : produced;
    }

    private sealed class FakeServer : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly Task completion;
        public List<string> Requests { get; } = [];
        public TaskCompletionSource FirstRequest { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Endpoint { get; }
        public bool HasPendingConnection => listener.Pending();

        public FakeServer(params Func<string, string>[] responses)
        {
            listener.Start();
            Endpoint = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
            completion = Serve(responses);
        }

        private async Task Serve(Func<string, string>[] responses)
        {
            try
            {
                foreach (var respond in responses)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                    await using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);
                    var request = new StringBuilder();
                    int length = 0;
                    while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 } line)
                    {
                        request.Append(line).Append("\r\n");
                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            length = int.Parse(line.Split(':', 2)[1]);
                    }
                    request.Append("\r\n");
                    var body = new char[length];
                    if (length > 0) await reader.ReadBlockAsync(body.AsMemory(), stop.Token);
                    request.Append(body);
                    var raw = request.ToString();
                    Requests.Add(raw);
                    FirstRequest.TrySetResult();
                    var response = respond(raw);
                    if (response == "stall") { await Task.Delay(Timeout.Infinite, stop.Token); continue; }
                    if (response == "format-unsupported")
                    {
                        const string rejected = "{}";
                        var rejectedBytes = Encoding.UTF8.GetBytes(rejected);
                        var rejectedHeader = $"HTTP/1.1 400 Bad Request\r\nContent-Type: application/json\r\nContent-Length: {rejectedBytes.Length}\r\nConnection: close\r\n\r\n";
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(rejectedHeader), stop.Token);
                        await stream.WriteAsync(rejectedBytes, stop.Token);
                        continue;
                    }
                    var bytes = Encoding.UTF8.GetBytes(response);
                    var header = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(header), stop.Token);
                    await stream.WriteAsync(bytes, stop.Token);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (SocketException) when (stop.IsCancellationRequested) { }
        }

        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            listener.Stop();
            await completion;
            stop.Dispose();
        }
    }
}
