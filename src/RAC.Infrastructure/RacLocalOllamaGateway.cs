using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.Infrastructure;

/// <summary>Advisory-only transport for one explicitly configured local Ollama instance.
/// Model metadata is reported by that instance, not cryptographic attestation of its server.
/// Share one gateway instance to enforce its single-flight capacity limit.
/// </summary>
public sealed class RacLocalOllamaGateway : IDisposable
{
    private const int MaxPromptBytes = 4096;
    private const int MaxResponseBytes = 32768;
    private static readonly Regex ModelName = new(
        @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}:[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex DigestPattern = new(@"\A[a-f0-9]{64}\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    // Fixed consultative wire schema, independent of caller/evidence values.
    // The service still validates hash equality, exact shape and distinct allowlisted focus.
    private static readonly object ChecklistSchema = new
    {
        type = "object",
        properties = new
        {
            advisory_sha256 = new { type = "string", pattern = "^[A-F0-9]{64}$", minLength = 64, maxLength = 64 },
            focus = new
            {
                type = "array",
                minItems = 1,
                maxItems = 3,
                items = new
                {
                    type = "string",
                    @enum = new[] { "VERIFY_SOURCE_INTEGRITY", "VERIFY_RECONCILIATION",
                        "VERIFY_ASSUMPTIONS", "VERIFY_EVIDENCE_FRESHNESS" }
                }
            }
        },
        required = new[] { "advisory_sha256", "focus" },
        additionalProperties = false
    };
    private readonly HttpClient client;
    private readonly Dictionary<string, string> models;
    private readonly TimeSpan deadline;
    private readonly int contextTokens;
    private readonly int outputTokens;
    // Single instance, monotonic degraded state after an ambiguous generation.
    // Recreating the process is not proof of server quiescence.
    private const int Idle=0, Active=1, Indeterminate=2;
    private int capacityState;

    public sealed record Result(string Status, string Model, string? ModelDigest, string? Text,
        int? PromptTokens, int? OutputTokens, TimeSpan Duration)
    {
        public string Provider => "OLLAMA_LOCAL";
        public int ExternalTokens => 0;
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public RacLocalOllamaGateway(string endpoint, IReadOnlyDictionary<string, string> approvedModels,
        TimeSpan deadline, int contextTokens, int outputTokens)
    {
        if (!ValidEndpoint(endpoint) || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
            throw new ArgumentException("Expected canonical HTTP numeric loopback with explicit port.", nameof(endpoint));
        ArgumentNullException.ThrowIfNull(approvedModels);
        if (approvedModels.Count is < 1 or > 16 || approvedModels.Any(p =>
                !ValidPin(p.Key,p.Value)))
            throw new ArgumentException("A bounded explicit model and digest allowlist is required.", nameof(approvedModels));
        if (deadline <= TimeSpan.Zero || deadline > TimeSpan.FromMinutes(2) ||
            contextTokens is < 256 or > 8192 || outputTokens is < 1 or > 1024 ||
            outputTokens >= contextTokens)
            throw new ArgumentException("Invalid inference limits.");

        models = new(approvedModels, StringComparer.Ordinal);
        this.deadline = deadline;
        this.contextTokens = contextTokens;
        this.outputTokens = outputTokens;
        // No injected transport, redirects, external proxy, credentials, cookies or fallback.
        // Numeric canonical loopback avoids DNS lookup and rebinding.
        client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            Credentials = null,
            AutomaticDecompression = DecompressionMethods.None,
            MaxConnectionsPerServer = 1,
            MaxResponseHeadersLength = 16,
            ConnectTimeout = deadline,
        })
        {
            BaseAddress = uri,
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    internal static bool ValidEndpoint(string? endpoint) =>
        Uri.TryCreate(endpoint,UriKind.Absolute,out var uri)&&
        uri.Scheme==Uri.UriSchemeHttp&&uri.Host is ("127.0.0.1" or "[::1]")&&
        uri.Port>0&&uri.AbsolutePath=="/"&&string.IsNullOrEmpty(uri.UserInfo)&&
        string.IsNullOrEmpty(uri.Query)&&string.IsNullOrEmpty(uri.Fragment)&&
        (endpoint==$"http://{uri.Host}:{uri.Port}"||endpoint==$"http://{uri.Host}:{uri.Port}/");

    internal static bool ValidPin(string model,string? digest)=>
        IsAllowedModelName(model)&&digest is not null&&DigestPattern.IsMatch(digest);

    private static bool IsAllowedModelName(string model) =>
        model is not null && ModelName.IsMatch(model) &&
        !model.Contains("cloud", StringComparison.OrdinalIgnoreCase);

    // Read-only metadata for a local advisory manifest; validates no live model or remote service.
    internal string? GetApprovedModelDigest(string model) =>
        model is not null && models.TryGetValue(model, out var digest) ? digest : null;

    public sealed record ReadinessResult(string Status,string? Model)
    {
        public bool ModelReportedMatch => Status=="MODEL_REPORTED_MATCH";
        public string Provider => "OLLAMA_LOCAL";
        public int ExternalTokens => 0;
        public bool InferenceVerified => false;
        public bool LicenseVerified => false;
        public bool ServerAttested => false;
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }
    /// <summary>Checks only the digest advertised by the configured local server.
    /// No generation, loaded-model, quality, licensing or server-attestation claim.
    /// Shares the inference capacity slot and bounded transport, without recording
    /// this metadata lookup as an inference invocation.</summary>
    public async Task<ReadinessResult> ProbeApprovedModelAsync(string model,CancellationToken cancellationToken=default)
    {
        ReadinessResult Fail(string status)=>new(status,null);
        if(cancellationToken.IsCancellationRequested)return Fail("CANCELLED");
        if(model is null||!models.TryGetValue(model,out var digest))return Fail("MODEL_DENIED");
        var previous=Interlocked.CompareExchange(ref capacityState,Active,Idle);
        if(previous!=Idle)return Fail(previous==Indeterminate?"UNAVAILABLE":"BUSY");
        try
        {
            using var budget=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(deadline);
            using var request=new HttpRequestMessage(HttpMethod.Get,"/api/tags");
            using var tags=await ReadJsonAsync(request,budget.Token);
            if(!ModelVerified(tags.RootElement,model,digest))return Fail("MODEL_UNVERIFIED");
            budget.Token.ThrowIfCancellationRequested();
            return new("MODEL_REPORTED_MATCH",model);
        }
        catch(OperationCanceledException){return Fail(cancellationToken.IsCancellationRequested?"CANCELLED":"TIMEOUT");}
        catch(HttpRequestException){return Fail("UNAVAILABLE");}
        catch(InvalidDataException){return Fail("INVALID_RESPONSE");}
        catch(IOException){return Fail("UNAVAILABLE");}
        catch(ObjectDisposedException){return Fail("UNAVAILABLE");}
        catch(JsonException){return Fail("INVALID_RESPONSE");}
        finally{Volatile.Write(ref capacityState,Idle);}
    }

    public Task<Result> GenerateAsync(string model, string prompt, CancellationToken cancellationToken = default)
        => GenerateObservedAsync(model, prompt, checklistSchema: false, cancellationToken);

    // Fixed protocol only for the internal consultative checklist consumer.
    // The public generic path never accepts a caller-specified format or schema.
    internal Task<Result> GenerateChecklistSchemaAsync(string model, string prompt, CancellationToken cancellationToken)
        => GenerateObservedAsync(model, prompt, checklistSchema: true, cancellationToken);

    // Instrument the single actual invocation boundary, not a dashboard fixture.
    // All early deny/busy/cancel returns and unhandled failures retain their existing semantics.
    private async Task<Result> GenerateObservedAsync(string model, string prompt, bool checklistSchema,
        CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.StartNew();
        Result? result = null;
        try
        {
            result = await GenerateCoreAsync(model, prompt, checklistSchema, cancellationToken);
            return result;
        }
        finally
        {
            // Also guard static instrument creation. Metrics are advisory, never
            // part of the local-only security, token validation or execution decision.
            try
            {
                RacLocalGatewayMetrics.Record(checklistSchema, result?.Status, result?.Duration ?? elapsed.Elapsed,
                    result?.PromptTokens, result?.OutputTokens);
            }
            catch { }
        }
    }

    private async Task<Result> GenerateCoreAsync(string model, string prompt, bool checklistSchema,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        Result Fail(string status) => new(status, models.ContainsKey(model ?? "") ? model! : "",
            null, null, null, null, stopwatch.Elapsed);

        if (cancellationToken.IsCancellationRequested) return Fail("CANCELLED");
        if (model is null || !models.TryGetValue(model, out var digest)) return Fail("MODEL_DENIED");
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > MaxPromptBytes ||
            Encoding.UTF8.GetByteCount(prompt) > MaxPromptBytes) return Fail("PROMPT_DENIED");
        var previous=Interlocked.CompareExchange(ref capacityState,Active,Idle);
        if(previous!=Idle)return Fail(previous==Indeterminate?"UNAVAILABLE":"BUSY");
        var dispatchPossible=false;
        var terminalReported=false;
        try
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(deadline);
            var token = budget.Token;
            using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/tags"))
            using (var tags = await ReadJsonAsync(request, token))
            {
                if (!ModelVerified(tags.RootElement, model, digest)) return Fail("MODEL_UNVERIFIED");
            }
            var options = new { num_ctx = contextTokens, num_predict = outputTokens };
            // The native schema requests structure only. The checklist service
            // still strictly verifies the entire untrusted response; no fallback.
            object payload = checklistSchema
                ? new { model, prompt, stream = false, format = ChecklistSchema, options }
                : new { model, prompt, stream = false, options };
            using var generation = new HttpRequestMessage(HttpMethod.Post, "/api/generate")
            {
                Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload))
            };
            generation.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            // From this boundary cancellation of the client does not establish
            // that the server stopped executing; deny any further socket if
            // a structurally terminal response cannot be established.
            token.ThrowIfCancellationRequested();
            dispatchPossible=true;
            using var answer = await ReadJsonAsync(generation, token);
            var root = answer.RootElement;
            // A complete bounded response from the matching non-remote model
            // with one done:true marker is terminal in the reported protocol.
            // This is not independent attestation of the host. Semantic/output
            // policy failures after that marker still reject the result.
            terminalReported=UniqueObject(root)&&!HasRemote(root)&&StringEquals(root,"model",model)&&
                root.TryGetProperty("done",out var done)&&done.ValueKind==JsonValueKind.True;
            if (!terminalReported ||
                !root.TryGetProperty("response", out var response) || response.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(response.GetString()) ||
                !TryTokenCount(root, "eval_count", out var produced) || produced > outputTokens ||
                !TryTokenCount(root, "prompt_eval_count", out var consumed) || consumed > contextTokens ||
                consumed + produced > contextTokens)
                return Fail("INVALID_RESPONSE");

            token.ThrowIfCancellationRequested();
            return new("SUCCESS", model, digest, response.GetString(), consumed, produced, stopwatch.Elapsed);
        }
        catch (OperationCanceledException) { return Fail(cancellationToken.IsCancellationRequested ? "CANCELLED" : "TIMEOUT"); }
        catch (HttpRequestException) { return Fail("UNAVAILABLE"); }
        catch (InvalidDataException) { return Fail("INVALID_RESPONSE"); }
        catch (IOException) { return Fail("UNAVAILABLE"); }
        catch (ObjectDisposedException) { return Fail("UNAVAILABLE"); }
        catch (JsonException) { return Fail("INVALID_RESPONSE"); }
        finally
        {
            // One atomic release, never expose idle between active and degraded.
            Volatile.Write(ref capacityState,dispatchPossible&&!terminalReported?Indeterminate:Idle);
        }
    }

    private async Task<JsonDocument> ReadJsonAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxResponseBytes ||
            response.Content.Headers.ContentEncoding.Count != 0 ||
            response.Content.Headers.ContentType?.MediaType != "application/json")
            throw new InvalidDataException("Unbounded or unsupported response.");
        await using var input = await response.Content.ReadAsStreamAsync(token);
        var data = new byte[MaxResponseBytes + 1];
        int received = 0;
        while (received < data.Length)
        {
            var read = await input.ReadAsync(data.AsMemory(received), token);
            if (read == 0) break;
            received += read;
        }
        if (received > MaxResponseBytes) throw new InvalidDataException("Response exceeds limit.");
        return JsonDocument.Parse(data.AsMemory(0, received), new JsonDocumentOptions { MaxDepth = 16 });
    }

    private static bool UniqueObject(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object &&
        element.EnumerateObject().Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() ==
        element.EnumerateObject().Count();

    private static bool StringEquals(JsonElement element, string key, string expected) =>
        element.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String &&
        property.GetString() == expected;

    private static bool HasRemote(JsonElement element) =>
        element.TryGetProperty("remote_host", out _) || element.TryGetProperty("remote_model", out _);

    private static bool TryTokenCount(JsonElement element, string key, out int count)
    {
        count = 0;
        return element.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.Number &&
            property.TryGetInt32(out count) && count >= 0;
    }

    private static bool ModelVerified(JsonElement root, string model, string digest)
    {
        if (!UniqueObject(root) || !root.TryGetProperty("models", out var entries) ||
            entries.ValueKind != JsonValueKind.Array) return false;
        var matches = 0;
        foreach (var entry in entries.EnumerateArray())
        {
            if (!UniqueObject(entry)) return false;
            if (!StringEquals(entry, "name", model)) continue;
            if (++matches != 1 || HasRemote(entry) || !StringEquals(entry, "digest", digest))
                return false;
        }
        return matches == 1;
    }

    public void Dispose() => client.Dispose();
}
