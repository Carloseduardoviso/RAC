using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

/// <summary>Literal proxy for the synthetic local-checklist rehearsal only.
/// The configured backend API remains the authority for owner/session validation.</summary>
internal static class RacLocalChecklistWebProxy
{
    private const string Path = "/api/ana/local-checklist/rehearsal";
    private const string ReadinessPath = "/api/ana/local-checklist/readiness";
    private const string RegistryPath = "/api/ana/local-checklist/registry";
    private const string Flag = "RacWeb:LocalChecklistRehearsal:Enabled";
    private const string Mode = "SYNTHETIC_PAPER";
    private const int MaximumRequestBytes = 256;
    private const int MaximumResponseBytes = 16 * 1024;
    // The API gateway has a fixed ten-second inference deadline. Allow a small
    // transport budget without resetting the clock for request or response streaming.
    private static readonly TimeSpan TotalDeadline = TimeSpan.FromSeconds(15);
    private static readonly string[] Flags =
    [
        "executionAuthorized", "tradingAuthorized", "promptActivationAuthorized",
        "semanticTruthVerified", "independentReviewVerified"
    ];
    private static readonly string[] ResponseKeys =
    [
        "mode", "scenario", "status", "deterministicStatus", "advisorySha256", "reviewFocus",
        "receipt", "gatewayStatus", .. Flags, "externalTokens"
    ];
    private static readonly string[] ReceiptKeys =
    [
        "manifest", "manifestSha256", "responseSha256", "producedUtc", "modelTag", "promptTokens", "outputTokens"
    ];
    private static readonly HashSet<string> FocusCodes = new(StringComparer.Ordinal)
    {
        "VERIFY_SOURCE_INTEGRITY", "VERIFY_RECONCILIATION", "VERIFY_ASSUMPTIONS", "VERIFY_EVIDENCE_FRESHNESS"
    };

    public static void Map(WebApplication app)
    {
        var enabledAtStartup = Enabled(app.Configuration);
        app.MapPost(Path, (HttpContext context, IHttpClientFactory factory, IConfiguration configuration) =>
            ForwardAsync(context, factory, configuration, enabledAtStartup));
        app.MapGet(ReadinessPath, (HttpContext context, IHttpClientFactory factory, IConfiguration configuration) =>
            ForwardMetadataAsync(context, factory, configuration, enabledAtStartup, ReadinessPath));
        app.MapGet(RegistryPath, (HttpContext context, IHttpClientFactory factory, IConfiguration configuration) =>
            ForwardMetadataAsync(context, factory, configuration, enabledAtStartup, RegistryPath));
    }

    // Two server-selected literal bodyless GET routes. Neither forwards any
    // caller-selected model or endpoint, and both share a total transport budget.
    private static async Task<IResult> ForwardMetadataAsync(HttpContext context,IHttpClientFactory factory,
        IConfiguration configuration,bool enabledAtStartup,string path)
    {
        context.Response.Headers.CacheControl="no-store";
        var registry=path==RegistryPath;
        if(context.Request.Path.Value!=path||context.Request.QueryString.HasValue||
           context.Features.Get<IHttpRequestFeature>()?.RawTarget!=path)
            return Results.NotFound();
        if(context.Request.ContentLength is >0||
           context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody==true)
            return Results.BadRequest();
        if(!RacBrainDepartmentGraphReceiptWebProxy.TrySession(context.Request,out var session))
            return Results.Unauthorized();
        var csrf=context.Request.Headers["X-RAC-CSRF"];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(403);
        if(!enabledAtStartup||!Enabled(configuration))return Results.StatusCode(503);
        var reload=configuration.GetReloadToken();
        var caller=context.RequestAborted;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(caller);
        budget.CancelAfter(TotalDeadline);
        var ct=budget.Token;
        using var request=new HttpRequestMessage(HttpMethod.Get,path);
        request.Headers.TryAddWithoutValidation("Cookie","RAC.Session="+session);
        request.Headers.TryAddWithoutValidation("X-RAC-CSRF","1");
        try
        {
            using var upstream=await factory.CreateClient("RAC.Api")
                .SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            ct.ThrowIfCancellationRequested();
            var status=(int)upstream.StatusCode;
            if(status is 401 or 403)return Results.StatusCode(status);
            if(registry&&status==503)return Results.StatusCode(503);
            if(registry?status!=200:status is not (200 or 429 or 502 or 503))return Results.StatusCode(502);
            var maximumBytes=registry?8192:2048;
            if(!string.Equals(upstream.Content.Headers.ContentType?.MediaType,"application/json",StringComparison.OrdinalIgnoreCase)||
               upstream.Content.Headers.ContentEncoding.Count>0||upstream.Content.Headers.ContentLength>maximumBytes)
                return Results.StatusCode(502);
            var bytes=new byte[maximumBytes+1];
            try
            {
                await using var stream=await upstream.Content.ReadAsStreamAsync(ct);
                var count=await ReadBoundedAsync(stream,bytes,ct);
                ct.ThrowIfCancellationRequested();
                if(count>maximumBytes)return Results.StatusCode(502);
                using var doc=JsonDocument.Parse(bytes.AsMemory(0,count),new JsonDocumentOptions{MaxDepth=4});
                if(registry?!ValidRegistry(doc.RootElement):!ValidReadiness(doc.RootElement,status))return Results.StatusCode(502);
                ct.ThrowIfCancellationRequested();
                if(reload.HasChanged||!Enabled(configuration))return Results.StatusCode(503);
                return Results.Json(doc.RootElement.Clone(),statusCode:status);
            }
            catch(JsonException){return Results.StatusCode(502);}
            finally{Array.Clear(bytes);}
        }
        catch(HttpRequestException) when(!caller.IsCancellationRequested){return Results.StatusCode(503);}
        catch(IOException) when(!caller.IsCancellationRequested){return Results.StatusCode(503);}
        catch(OperationCanceledException) when(!caller.IsCancellationRequested){return Results.StatusCode(503);}
    }

    private static readonly string[] RegistryFlags=
        ["measurementsVerified","licenseVerified","serverAttested","executionAuthorized","tradingAuthorized"];
    private static readonly string[] RegistryFields=
        ["model","task","qualityBasisPoints","latencyMilliseconds","contextTokens","capacitySlots","eligible","selected"];
    private static bool ValidModelTag(string? model) =>
        model is not null&&!model.Contains("cloud",StringComparison.OrdinalIgnoreCase)&&
        System.Text.RegularExpressions.Regex.IsMatch(model,@"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}:[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.NonBacktracking);

    private static bool ValidRegistry(JsonElement root)
    {
        if(!ExactKeys(root,["source","selectedModel","models","externalTokens",..RegistryFlags])||
           RegistryFlags.Any(key=>root.GetProperty(key).ValueKind!=JsonValueKind.False)||
           !Integer(root.GetProperty("externalTokens"),0,out _)||
           !ValidModelTag(String(root,"selectedModel")))return false;
        var source=String(root,"source");
        if(source is not ("LEGACY_PIN" or "OPERATOR_DECLARED"))return false;
        var models=root.GetProperty("models");
        if(models.ValueKind!=JsonValueKind.Array||models.GetArrayLength() is <1 or >16)return false;
        var legacy=source=="LEGACY_PIN";
        if(legacy&&models.GetArrayLength()!=1)return false;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var eligible=new List<(string Model,int Quality,int Latency)>();
        var selection=String(root,"selectedModel");
        var selectedCount=0;
        foreach(var item in models.EnumerateArray())
        {
            if(!ExactKeys(item,RegistryFields)||String(item,"task")!="ANA_CHECKLIST")return false;
            var model=String(item,"model");
            if(!ValidModelTag(model)||!names.Add(model!))return false;
            var selected=item.GetProperty("selected").ValueKind;
            var declaredEligible=item.GetProperty("eligible").ValueKind;
            if(selected is not (JsonValueKind.True or JsonValueKind.False)||
               declaredEligible is not (JsonValueKind.True or JsonValueKind.False)||
               (selected==JsonValueKind.True)!=(model==selection))return false;
            if(selected==JsonValueKind.True)selectedCount++;
            if(legacy)
            {
                if(declaredEligible!=JsonValueKind.True||selected!=JsonValueKind.True||
                   RegistryFields.Skip(2).Take(4).Any(key=>item.GetProperty(key).ValueKind!=JsonValueKind.Null))return false;
                continue;
            }
            if(!Integer(item.GetProperty("qualityBasisPoints"),10000,out var quality)||
               !Integer(item.GetProperty("latencyMilliseconds"),120000,out var latency)||latency<1||
               !Integer(item.GetProperty("contextTokens"),8192,out var context)||context<256||
               !Integer(item.GetProperty("capacitySlots"),1,out var slots))return false;
            var valid=quality>0&&latency<=10000&&context>=1024&&slots==1;
            if((declaredEligible==JsonValueKind.True)!=valid||selected==JsonValueKind.True&&!valid)return false;
            if(valid)eligible.Add((model!,quality,latency));
        }
        return selectedCount==1&&(legacy||eligible.Count>0&&
            eligible.OrderByDescending(x=>x.Quality).ThenBy(x=>x.Latency).ThenBy(x=>x.Model,StringComparer.Ordinal)
                .First().Model==selection);
    }

    private static readonly string[] ReadinessFlags=
        ["inferenceVerified","licenseVerified","serverAttested","executionAuthorized","tradingAuthorized"];
    private static bool ValidReadiness(JsonElement root,int status)
    {
        if(!ExactKeys(root,["status","model","modelReportedMatch","provider","externalTokens",..ReadinessFlags])||
           String(root,"provider")!="OLLAMA_LOCAL"||!Integer(root.GetProperty("externalTokens"),0,out _)||
           ReadinessFlags.Any(key=>root.GetProperty(key).ValueKind!=JsonValueKind.False))
            return false;
        var state=String(root,"status");
        if(status==200)
        {
            var model=String(root,"model");
            return state=="MODEL_REPORTED_MATCH"&&root.GetProperty("modelReportedMatch").ValueKind==JsonValueKind.True&&
                model is not null&&!model.Contains("cloud",StringComparison.OrdinalIgnoreCase)&&
                System.Text.RegularExpressions.Regex.IsMatch(model,@"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}:[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}\z",
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.NonBacktracking);
        }
        return root.GetProperty("model").ValueKind==JsonValueKind.Null&&
            root.GetProperty("modelReportedMatch").ValueKind==JsonValueKind.False&&
            (status==429?state=="BUSY":status==502?state=="INVALID_RESPONSE":
                state is "UNAVAILABLE" or "CANCELLED" or "MODEL_DENIED" or "MODEL_UNVERIFIED" or "TIMEOUT");
    }
    private static bool Enabled(IConfiguration config) =>
        string.Equals(config[Flag], "true", StringComparison.OrdinalIgnoreCase);

    private static async Task<IResult> ForwardAsync(HttpContext context, IHttpClientFactory factory,
        IConfiguration configuration, bool enabledAtStartup)
    {
        context.Response.Headers.CacheControl = "no-store";
        var clientAborted = context.RequestAborted;
        if (context.Request.Path.Value != Path || context.Request.QueryString.HasValue ||
            !string.Equals(context.Features.Get<IHttpRequestFeature>()?.RawTarget, Path, StringComparison.Ordinal))
            return Results.NotFound();

        // Only the existing session cookie reaches the API; no supplied owner claim,
        // bearer or caller identity is forwarded. The API authenticates and authorizes it.
        if (!context.Request.Cookies.TryGetValue("RAC.Session", out var session) ||
            session.Length is < 1 or > 8192 ||
            !session.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        var csrf = context.Request.Headers["X-RAC-CSRF"];
        if (csrf.Count != 1 || !string.Equals(csrf[0], "1", StringComparison.Ordinal))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (!enabledAtStartup || !Enabled(configuration))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (context.Request.ContentLength > MaximumRequestBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (!context.Request.HasJsonContentType())
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(clientAborted);
        budget.CancelAfter(TotalDeadline);
        var ct = budget.Token;

        string? scenario;
        var input = new byte[MaximumRequestBytes + 1];
        try
        {
            var count = await ReadBoundedAsync(context.Request.Body, input, ct);
            ct.ThrowIfCancellationRequested();
            if (count > MaximumRequestBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            using var doc = JsonDocument.Parse(input.AsMemory(0, count), new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            if (!ExactKeys(root, ["mode", "scenario"]) || String(root, "mode") != Mode ||
                !KnownScenario(scenario = String(root, "scenario")))
                return Results.BadRequest();
        }
        catch (JsonException) { return Results.BadRequest(); }
        catch (OperationCanceledException) when (!clientAborted.IsCancellationRequested && budget.IsCancellationRequested)
        { return Results.StatusCode(StatusCodes.Status408RequestTimeout); }
        finally { Array.Clear(input); }

        clientAborted.ThrowIfCancellationRequested();
        if (budget.IsCancellationRequested) return Results.StatusCode(StatusCodes.Status408RequestTimeout);
        if (!Enabled(configuration)) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        using var request = new HttpRequestMessage(HttpMethod.Post, Path);
        request.Headers.TryAddWithoutValidation("Cookie", "RAC.Session=" + session);
        request.Headers.TryAddWithoutValidation("X-RAC-CSRF", "1");
        request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(new { mode = Mode, scenario }));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        try
        {
            using var response = await factory.CreateClient("RAC.Api")
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            ct.ThrowIfCancellationRequested();
            var status = (int)response.StatusCode;
            // Never pass through redirects, cookies, arbitrary error bodies or headers.
            if (status != StatusCodes.Status200OK)
                return Results.StatusCode(status is 400 or 401 or 403 or 404 or 413 or 415 or 429 or 502 or 503 ? status : 502);
            if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
                response.Content.Headers.ContentEncoding.Count != 0 ||
                response.Content.Headers.ContentLength > MaximumResponseBytes)
                return Results.StatusCode(StatusCodes.Status502BadGateway);
            var bytes = new byte[MaximumResponseBytes + 1];
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                var count = await ReadBoundedAsync(stream, bytes, ct);
                ct.ThrowIfCancellationRequested();
                if (count > MaximumResponseBytes)
                    return Results.StatusCode(StatusCodes.Status502BadGateway);
                using var doc = JsonDocument.Parse(bytes.AsMemory(0, count), new JsonDocumentOptions { MaxDepth = 16 });
                return Project(doc.RootElement, scenario!) ?? Results.StatusCode(StatusCodes.Status502BadGateway);
            }
            catch (JsonException) { return Results.StatusCode(StatusCodes.Status502BadGateway); }
            finally { Array.Clear(bytes); }
        }
        catch (HttpRequestException) when (!clientAborted.IsCancellationRequested) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
        catch (IOException) when (!clientAborted.IsCancellationRequested) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
        catch (OperationCanceledException) when (!clientAborted.IsCancellationRequested)
        { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
    }

    private static async Task<int> ReadBoundedAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int count = 0;
        while (count < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(count), ct);
            if (read == 0) break;
            count += read;
        }
        return count;
    }

    private static IResult? Project(JsonElement root, string scenario)
    {
        if (!ExactKeys(root, ResponseKeys) || String(root, "mode") != Mode || String(root, "scenario") != scenario ||
            Flags.Any(key => root.GetProperty(key).ValueKind != JsonValueKind.False) ||
            !Integer(root.GetProperty("externalTokens"), 0, out _) ||
            !Digest(String(root, "advisorySha256")))
            return null;

        var (expectedStatus, expectedDeterministic) = scenario switch
        {
            "COMPLETE_DECLARED" => ("LOCAL_REVIEW_CHECKLIST", "HUMAN_REVIEW_REQUIRED"),
            "RISK_NOTICE" => ("DETERMINISTIC_BLOCKED", "RISK_REVIEW_REQUIRED"),
            "MALFORMED_REPORT" => ("MALFORMED_CURRENT_EVIDENCE", "INCOMPLETE_REVIEW"),
            _ => ("DETERMINISTIC_BLOCKED", "INCOMPLETE_REVIEW")
        };
        if (String(root, "status") != expectedStatus || String(root, "deterministicStatus") != expectedDeterministic)
            return null;

        var focus = root.GetProperty("reviewFocus");
        var receipt = root.GetProperty("receipt");
        var gateway = root.GetProperty("gatewayStatus");
        if (focus.ValueKind != JsonValueKind.Array) return null;
        var codes = new List<string>();
        object? projectedReceipt = null;
        string? gatewayStatus = null;
        if (scenario == "COMPLETE_DECLARED")
        {
            if (focus.GetArrayLength() is < 1 or > 3 || String(root, "gatewayStatus") != "SUCCESS" ||
                !ExactKeys(receipt, ReceiptKeys) || !Digest(String(receipt, "manifestSha256")) ||
                !Digest(String(receipt, "responseSha256")) ||
                receipt.GetProperty("manifest").ValueKind != JsonValueKind.Object ||
                String(receipt, "modelTag") is not { Length: > 0 and <= 128 } ||
                receipt.GetProperty("producedUtc").ValueKind != JsonValueKind.String ||
                !receipt.GetProperty("producedUtc").TryGetDateTimeOffset(out _) ||
                !Integer(receipt.GetProperty("promptTokens"), 1024, out var promptTokens) ||
                !Integer(receipt.GetProperty("outputTokens"), 128, out var outputTokens) ||
                promptTokens + outputTokens > 1024)
                return null;
            foreach (var item in focus.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } code ||
                    !FocusCodes.Contains(code) || codes.Contains(code, StringComparer.Ordinal))
                    return null;
                codes.Add(code);
            }
            // Intentionally omit raw manifest, model tag and timestamps. Only bounded
            // checklist codes and structural receipt metadata may reach the browser.
            projectedReceipt = new
            {
                manifestSha256 = String(receipt, "manifestSha256"),
                responseSha256 = String(receipt, "responseSha256"),
                promptTokens, outputTokens
            };
            gatewayStatus = "SUCCESS";
        }
        else if (focus.GetArrayLength() != 0 || receipt.ValueKind != JsonValueKind.Null ||
            gateway.ValueKind != JsonValueKind.Null)
            return null;

        return Results.Json(new
        {
            mode = Mode, scenario, status = expectedStatus, deterministicStatus = expectedDeterministic,
            advisorySha256 = String(root, "advisorySha256"), reviewFocus = codes,
            receipt = projectedReceipt, gatewayStatus, executionAuthorized = false,
            tradingAuthorized = false, promptActivationAuthorized = false,
            semanticTruthVerified = false, independentReviewVerified = false, externalTokens = 0
        });
    }

    private static bool ExactKeys(JsonElement element, IReadOnlyList<string> keys)
    {
        if (element.ValueKind != JsonValueKind.Object) return false;
        var actual = element.EnumerateObject().Select(x => x.Name).ToArray();
        return actual.Length == keys.Count && actual.Distinct(StringComparer.Ordinal).Count() == keys.Count &&
            keys.All(key => actual.Contains(key, StringComparer.Ordinal));
    }

    private static string? String(JsonElement element, string key) =>
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool KnownScenario(string? scenario) =>
        scenario is "COMPLETE_DECLARED" or "RISK_NOTICE" or "MALFORMED_REPORT" or "INCOMPLETE";

    private static bool Digest(string? value) =>
        value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static bool Integer(JsonElement value, int maximum, out int number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number) &&
            number >= 0 && number <= maximum;
    }
}
