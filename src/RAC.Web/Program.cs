using System.Globalization;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http.Features;

var builder = WebApplication.CreateBuilder(args);
var backendUrl = builder.Configuration["RacApi:BaseUrl"] ?? "http://localhost:5080";
if (!Uri.TryCreate(backendUrl, UriKind.Absolute, out var backend) ||
    (backend.Scheme != Uri.UriSchemeHttp && backend.Scheme != Uri.UriSchemeHttps))
    throw new InvalidOperationException("RacApi:BaseUrl must be a valid HTTP(S) URL.");

builder.Services.AddHttpClient("RAC.Api", client =>
{
    client.BaseAddress = backend;
    client.Timeout = TimeSpan.FromSeconds(45);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    UseCookies = false, // Never pool browser authentication cookies across users.
    AllowAutoRedirect = false
});
// A separate timeout for the manually triggered, 36-request maximum public
// research route. Normal proxy requests retain their original 45s timeout.
builder.Services.AddHttpClient("RAC.Api.ExtendedResearch", client =>
{
    client.BaseAddress = backend;
    client.Timeout = TimeSpan.FromSeconds(150);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    UseCookies = false,
    AllowAutoRedirect = false
});
var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
RacLocalChecklistWebProxy.Map(app);
RacBrainDepartmentGraphWebProxy.Map(app);
RacBrainDepartmentGraphReceiptWebProxy.Map(app);
RacBrainKnowledgePreflightWebProxy.Map(app);
RacLocalModelDraftWebProxy.Map(app);
RacBrainLessonReferenceNominationWebProxy.Map(app);
RacUniversityCurriculumWebProxy.Map(app);

var getRoutes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "/api/admin/executive-report-demo", "/api/improvements/dashboard", "/api/admin/agents", "/api/admin/agents/activity", "/api/admin/organization/departments", "/api/admin/organization/evaluation-policy", "/api/agents/me/permissions", "/api/research/human-scientific-queue", "/api/ana/advisories", "/api/health", "/api/state", "/api/history", "/api/auth/me",
    "/api/research/shadow-dashboard", "/api/research/three-month-dashboard",
    "/api/research/overfit-screen", "/api/research/six-month-validation",
    "/api/research/frozen-decisions", "/api/research/robustness",
    "/api/risk/policies", "/api/risk/safety-monitoring", "/api/paper/risk-review",
    "/api/market/overview", "/api/strategy/overview", "/api/strategy/validation", "/api/strategy/shadow-comparison", "/api/strategy/walk-forward", "/api/strategy/extended-history", "/api/paper/status", "/api/paper/validation-chain", "/api/testnet/execution/status", "/api/paper/monitoring", "/api/binance/testnet/ping",
    "/api/binance/spot/status", "/api/binance/spot/balances",
    "/api/portfolio/history", "/api/portfolio/activity/history"
};
var postRoutes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "/api/ana/rebeca/market-review", "/api/paper/recovery-decision", "/api/auth/login", "/api/auth/logout", "/api/risk/review", "/api/risk/policies",
    "/api/control/start", "/api/control/pause", "/api/control/step", "/api/control/reset",
    "/api/portfolio/snapshot", "/api/portfolio/plan", "/api/portfolio/cashflows",
    "/api/portfolio/activity/import", "/api/admin/organization/evaluation-policy", "/api/paper/start", "/api/paper/pause",
    "/api/testnet/execution/start", "/api/testnet/execution/pause", "/api/testnet/execution/emergency"
};

app.MapMethods("/api/{**path}", ["GET", "POST", "DELETE", "PUT"], async (HttpContext context, IHttpClientFactory factory) =>
{
    var path = context.Request.Path.Value ?? "";
    var validSymbolPath = path.StartsWith("/api/binance/testnet/symbol/", StringComparison.OrdinalIgnoreCase) &&
        path["/api/binance/testnet/symbol/".Length..] is var symbol &&
        symbol.Length is > 0 and <= 12 && symbol.All(char.IsAsciiLetterOrDigit);
    var marketCandlePath = path.StartsWith("/api/market/candles/", StringComparison.OrdinalIgnoreCase) &&
        path["/api/market/candles/".Length..] is var marketSymbol &&
        marketSymbol.Length is > 0 and <= 12 && marketSymbol.All(char.IsAsciiLetterOrDigit);
    var strategyBacktestPath = path.StartsWith("/api/strategy/backtest/", StringComparison.OrdinalIgnoreCase) &&
        path["/api/strategy/backtest/".Length..] is var strategySymbol &&
        strategySymbol.Length is > 0 and <= 12 && strategySymbol.All(char.IsAsciiLetterOrDigit);
    var policyReviewPath = path.StartsWith("/api/risk/policies/", StringComparison.OrdinalIgnoreCase) &&
        path.EndsWith("/review", StringComparison.OrdinalIgnoreCase) &&
        path["/api/risk/policies/".Length..^"/review".Length] is var policyId &&
        long.TryParse(policyId, out var parsedId) && parsedId > 0 &&
        policyId.Length <= 18 && policyId.All(char.IsAsciiDigit);
    // Read-only transition preflight and human opinions: only MEL-NNNNNN under this allowlist.
    // No dynamic status change, implementation approval or financial routes.
    var improvementSegments = path.Split('/');
    var improvementPath = improvementSegments.Length == 5 &&
        improvementSegments[1].Equals("api", StringComparison.Ordinal) &&
        improvementSegments[2].Equals("improvements", StringComparison.Ordinal) &&
        improvementSegments[3].Length == 10 &&
        improvementSegments[3].StartsWith("MEL-", StringComparison.Ordinal) &&
        improvementSegments[3].AsSpan(4).ToArray().All(char.IsAsciiDigit) &&
        (improvementSegments[4] is "review" or "decisions" or "transition-readiness" or "transition-requests" or "transition-attestations" or "evidence-integrity") &&
        !context.Request.QueryString.HasValue;
    var evidencePreflight = improvementSegments.Length == 5 &&
        improvementSegments[1] == "api" && improvementSegments[2] == "improvements" &&
        improvementSegments[3].Length == 10 && improvementSegments[3].StartsWith("MEL-", StringComparison.Ordinal) &&
        improvementSegments[3].AsSpan(4).ToArray().All(char.IsAsciiDigit) &&
        improvementSegments[4] == "evidence-preflight" &&
        context.Request.Query.Count == 1 &&
        context.Request.Query["transitionRequestId"].Count == 1 &&
        Guid.TryParseExact(context.Request.Query["transitionRequestId"][0], "D", out var preflightId) &&
        preflightId != Guid.Empty;
    var improvementRead = improvementPath || evidencePreflight;
    var improvementDecision = improvementPath && (improvementSegments[4] is "decisions" or "transition-requests" or "transition-attestations" or "evidence-integrity");
    var scientificRead = path.StartsWith("/api/research/human-scientific-review/", StringComparison.OrdinalIgnoreCase) &&
        Guid.TryParseExact(path["/api/research/human-scientific-review/".Length..], "D", out var reviewId) && reviewId != Guid.Empty;
    var scientificDecision = path.StartsWith("/api/research/human-scientific-decisions/", StringComparison.OrdinalIgnoreCase) &&
        Guid.TryParseExact(path["/api/research/human-scientific-decisions/".Length..], "D", out var decisionId) && decisionId != Guid.Empty;
    var homologationPath = path.StartsWith("/api/admin/agents/", StringComparison.OrdinalIgnoreCase) &&
        path.Split('/').Length == 7 &&
        (path.Split('/')[4].Equals("ana", StringComparison.OrdinalIgnoreCase) ||
         path.Split('/')[4].Equals("rebeca", StringComparison.OrdinalIgnoreCase) ||
         path.Split('/')[4].Equals("carlos", StringComparison.OrdinalIgnoreCase)) &&
        path.Split('/')[5].Equals("homologation", StringComparison.OrdinalIgnoreCase) &&
        (path.Split('/')[6].Equals("start", StringComparison.OrdinalIgnoreCase) ||
         path.Split('/')[6].Equals("stop", StringComparison.OrdinalIgnoreCase));
    var agentDiagnostic = path.StartsWith("/api/admin/agents/", StringComparison.OrdinalIgnoreCase) &&
        path.Split('/').Length == 6 &&
        (path.Split('/')[4].Equals("ana", StringComparison.OrdinalIgnoreCase) ||
         path.Split('/')[4].Equals("rebeca", StringComparison.OrdinalIgnoreCase) ||
         path.Split('/')[4].Equals("carlos", StringComparison.OrdinalIgnoreCase)) &&
        path.Split('/')[5].Equals("diagnostics", StringComparison.OrdinalIgnoreCase);
    var agentCredentialIssue = path.StartsWith("/api/agents/", StringComparison.OrdinalIgnoreCase) &&
        path.EndsWith("/credentials", StringComparison.OrdinalIgnoreCase) &&
        path["/api/agents/".Length..^"/credentials".Length] is var issuingAgent &&
        (issuingAgent.Equals("ana", StringComparison.OrdinalIgnoreCase) ||
         issuingAgent.Equals("rebeca", StringComparison.OrdinalIgnoreCase) ||
         issuingAgent.Equals("carlos", StringComparison.OrdinalIgnoreCase));
    var agentCredentialRevoke = path.StartsWith("/api/agents/", StringComparison.OrdinalIgnoreCase) &&
        path.Split('/').Length == 6 &&
        (path.Split('/')[3].Equals("ana", StringComparison.OrdinalIgnoreCase) ||
         path.Split('/')[3].Equals("rebeca", StringComparison.OrdinalIgnoreCase) ||
         path.Split('/')[3].Equals("carlos", StringComparison.OrdinalIgnoreCase)) &&
        path.Split('/')[4].Equals("credentials", StringComparison.OrdinalIgnoreCase) &&
        Guid.TryParseExact(path.Split('/')[5], "D", out var credentialId) && credentialId != Guid.Empty;
    // Broker metadata requires an exact, unescaped path and no query parameters.
    // PUT is permitted for this item shape only, never another API route.
    var brokerPathIsLiteral = !context.Request.QueryString.HasValue &&
        string.Equals(context.Features.Get<IHttpRequestFeature>()?.RawTarget,path,StringComparison.Ordinal);
    var brokerRoot = brokerPathIsLiteral && path == "/api/admin/broker-accounts";
    var brokerProviders = brokerPathIsLiteral && path == "/api/admin/broker-accounts/providers";
    var brokerSegments = path.Split('/');
    var brokerItemScope = brokerPathIsLiteral && brokerSegments.Length is 7 or 8 &&
        brokerSegments[0] == "" && brokerSegments[1] == "api" && brokerSegments[2] == "admin" &&
        brokerSegments[3] == "broker-accounts" &&
        brokerSegments[4].Length == 36 && Guid.TryParseExact(brokerSegments[4],"D",out var brokerId) && brokerId != Guid.Empty &&
        brokerSegments[5].Length is >= 2 and <= 32 && brokerSegments[5][0] is >= 'A' and <= 'Z' &&
        brokerSegments[5].All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_') &&
        brokerSegments[6] is "PAPER" or "TESTNET" or "REAL";
    var brokerItem = brokerItemScope && brokerSegments.Length == 7;
    var brokerPublicStatus = brokerItemScope && brokerSegments.Length == 8 &&
        brokerSegments[6] == "PAPER" && brokerSegments[7] == "public-feed-status" &&
        context.Request.ContentLength is null or 0 && !context.Request.Headers.ContainsKey("Transfer-Encoding");
    // Succession preview is GET-only, exact path and canonical query.
    // The API remains the authority for owner authentication.
    var successionOutgoing = context.Request.Query["outgoingId"];
    var successionSuccessor = context.Request.Query["successorId"];
    static bool ValidSuccessionId(string? value) => value is { Length: > 0 and <= 80 } &&
        char.IsAsciiLetterOrDigit(value[0]) &&
        value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    var successionQuery = successionOutgoing.Count == 1 && successionSuccessor.Count == 1 ?
        "?outgoingId=" + successionOutgoing[0] + "&successorId=" + successionSuccessor[0] : "";
    var successionPreview = path == "/api/admin/organization/succession-preview" &&
        context.Request.Query.Count == 2 && successionOutgoing.Count == 1 && successionSuccessor.Count == 1 &&
        ValidSuccessionId(successionOutgoing[0]) && ValidSuccessionId(successionSuccessor[0]) &&
        string.Equals(context.Features.Get<IHttpRequestFeature>()?.RawTarget, path + successionQuery, StringComparison.Ordinal);

    // PAPER capital summary: fixed read-only owner API route; never use the
    // case-insensitive generic allowlist or accept caller-supplied account data.
    const string paperCapitalPath = "/api/admin/paper/capital-review";
    if (path.Equals(paperCapitalPath, StringComparison.OrdinalIgnoreCase))
        context.Response.Headers.CacheControl = "no-store";
    var paperCapitalReview = path == paperCapitalPath &&
        !context.Request.QueryString.HasValue && context.Request.ContentLength is null or 0 &&
        !context.Request.Headers.ContainsKey("Transfer-Encoding") &&
        string.Equals(context.Features.Get<IHttpRequestFeature>()?.RawTarget, paperCapitalPath, StringComparison.Ordinal);

    // Global instrument archive: exact read-only path and canonical replay coordinates.
    // API independently authorizes the administrator; no caller identity is forwarded.
    const string instrumentHistoryPath = "/api/admin/instrument-catalog/history";
    if (path.Equals(instrumentHistoryPath, StringComparison.OrdinalIgnoreCase))
        context.Response.Headers.CacheControl = "no-store";
    string? instrumentHistoryQuery = null;
    var instrumentRawTarget = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
    if (path == instrumentHistoryPath && context.Request.ContentLength is null or 0 &&
        !context.Request.Headers.ContainsKey("Transfer-Encoding"))
    {
        if (!context.Request.QueryString.HasValue &&
            string.Equals(instrumentRawTarget, instrumentHistoryPath, StringComparison.Ordinal))
            instrumentHistoryQuery = "";
        else if (context.Request.QueryString.Value is { Length: > 1 and <= 160 } &&
            context.Request.Query.Count == 2 &&
            context.Request.Query.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(["asOf", "watermark"]) &&
            context.Request.Query["asOf"].Count == 1 && context.Request.Query["watermark"].Count == 1)
        {
            var rawDate = context.Request.Query["asOf"][0];
            var rawWatermark = context.Request.Query["watermark"][0];
            const string secondsFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
            const string precisionFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";
            var now = DateTimeOffset.UtcNow;
            if (DateTimeOffset.TryParseExact(rawDate, [secondsFormat, precisionFormat], CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var asOf) &&
                (rawDate == asOf.ToString(secondsFormat,CultureInfo.InvariantCulture) ||
                    rawDate == asOf.ToString(precisionFormat,CultureInfo.InvariantCulture)) &&
                asOf <= now && asOf >= now.AddDays(-365) &&
                long.TryParse(rawWatermark, NumberStyles.None, CultureInfo.InvariantCulture, out var watermark) &&
                watermark is >= 0 and <= 9007199254740991L &&
                rawWatermark == watermark.ToString(CultureInfo.InvariantCulture))
            {
                var canonical = "?asOf=" + rawDate + "&watermark=" + rawWatermark;
                if (string.Equals(instrumentRawTarget, instrumentHistoryPath + canonical, StringComparison.Ordinal))
                    instrumentHistoryQuery = canonical;
            }
        }
    }
    var instrumentHistory = instrumentHistoryQuery is not null;

    // Stateless patrimonial simulation: exact path, never a real wallet or order route.
    var patrimonialSimulation = brokerPathIsLiteral && path == "/api/admin/patrimonial-simulation";
    if (patrimonialSimulation) context.Response.Headers.CacheControl = "no-store";

    // Dedicated, bounded query for fictional report preferences only.
    const string executivePreviewPath = "/api/admin/executive-report-preview";
    var executivePreviewQuery = context.Request.QueryString.Value;
    var executivePreview = path == executivePreviewPath &&
        HttpMethods.IsGet(context.Request.Method) &&
        context.Request.ContentLength is null or 0 &&
        !context.Request.Headers.ContainsKey("Transfer-Encoding") &&
        executivePreviewQuery is { Length: > 0 and <= 300 } &&
        executivePreviewQuery.All(c=>char.IsAsciiLetterOrDigit(c)||c is '?' or '&' or '=' or ',') &&
        string.Equals(context.Features.Get<IHttpRequestFeature>()?.RawTarget,
            executivePreviewPath+executivePreviewQuery,StringComparison.Ordinal);
    if(executivePreview)context.Response.Headers.CacheControl="no-store";

    var permitted = HttpMethods.IsGet(context.Request.Method)
        ? getRoutes.Contains(path) || validSymbolPath || marketCandlePath || strategyBacktestPath || scientificRead || improvementRead || brokerRoot || brokerProviders || brokerItem || brokerPublicStatus || successionPreview || paperCapitalReview || instrumentHistory || executivePreview
        : HttpMethods.IsPost(context.Request.Method)
            ? postRoutes.Contains(path) || policyReviewPath || scientificDecision || homologationPath || agentDiagnostic || agentCredentialIssue || improvementDecision || brokerRoot || patrimonialSimulation
            : HttpMethods.IsPut(context.Request.Method) ? brokerItem
            : HttpMethods.IsDelete(context.Request.Method) && agentCredentialRevoke;
    if (!permitted) return Results.NotFound();

    // These routes are a fixed allowlist, not an unrestricted reverse proxy.
    var forwardQuery = evidencePreflight
        ? "?transitionRequestId=" + context.Request.Query["transitionRequestId"][0]
        : successionPreview ? successionQuery
        : instrumentHistory ? instrumentHistoryQuery!
        : executivePreview ? executivePreviewQuery!
        : scientificRead ? context.Request.QueryString.Value : "";
    if(scientificRead)
    {
        var evidenceValues=context.Request.Query["evidenceId"];
        if(evidenceValues.Count!=1 || string.IsNullOrWhiteSpace(evidenceValues[0]) ||
           evidenceValues[0]!.Length>128 || evidenceValues[0]!.Any(char.IsControl))
            return Results.BadRequest();
        if(context.Request.Query.Count!=1) return Results.BadRequest();
    }
    using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), path + forwardQuery);
    if (context.Request.Cookies.TryGetValue("RAC.Session", out var session))
        request.Headers.TryAddWithoutValidation("Cookie", "RAC.Session=" + session);

    if (HttpMethods.IsDelete(context.Request.Method) &&
        context.Request.Headers["X-RAC-CSRF"] != "1")
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (HttpMethods.IsDelete(context.Request.Method))
        request.Headers.TryAddWithoutValidation("X-RAC-CSRF", "1");

    if (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method))
    {
        var requestLimit = improvementPath && improvementSegments[4] == "evidence-integrity" ?
            1_500_000 : 16_384;
        var maxBody = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (maxBody is { IsReadOnly: false }) maxBody.MaxRequestBodySize = requestLimit;
        if (context.Request.ContentLength > requestLimit)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (!context.Request.HasJsonContentType())
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        var csrf = context.Request.Headers["X-RAC-CSRF"];
        if (csrf.Count != 1 || !string.Equals(csrf[0],"1",StringComparison.Ordinal))
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        request.Headers.TryAddWithoutValidation("X-RAC-CSRF", "1");
        if (patrimonialSimulation)
        {
            // Do not stream an oversized/partial simulation request to the backend, even when chunked.
            var bytes = new byte[requestLimit + 1];
            var used = 0;
            try
            {
                while (used < bytes.Length)
                {
                    var count = await context.Request.Body.ReadAsync(bytes.AsMemory(used), context.RequestAborted);
                    if (count == 0) break;
                    used += count;
                }
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
            if (used > requestLimit) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            request.Content = new ByteArrayContent(bytes, 0, used);
        }
        else request.Content = new StreamContent(context.Request.Body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
    }

    // ResponseHeadersRead limits HttpClient.Timeout to the headers phase.
    // Keep one deadline for the catalog request, including its bounded body.
    using var instrumentDeadline = instrumentHistory
        ? CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted)
        : null;
    instrumentDeadline?.CancelAfter(TimeSpan.FromSeconds(45));
    var upstreamCancellation = instrumentDeadline?.Token ?? context.RequestAborted;
    HttpResponseMessage upstream;
    try
    {
        upstream = await factory.CreateClient(
            path.Equals("/api/strategy/extended-history", StringComparison.OrdinalIgnoreCase)
                ? "RAC.Api.ExtendedResearch" : "RAC.Api")
        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, upstreamCancellation);
    }
    catch (Exception ex) when (instrumentHistory && !context.RequestAborted.IsCancellationRequested &&
        ex is HttpRequestException or IOException or OperationCanceledException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    using var response = upstream;
    byte[] body;
    if (instrumentHistory)
    {
        // The archive API caps rows; the proxy also caps response bytes, so an
        // oversized or broken upstream cannot leak a partial catalog to the UI.
        const int maximumResponse = 2 * 1024 * 1024;
        string? mediaType = response.Content.Headers.ContentType?.MediaType;
        if ((response.IsSuccessStatusCode || mediaType is not null) &&
            !string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(mediaType, "application/problem+json", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if (response.Content.Headers.ContentLength > maximumResponse)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        try
        {
            await using var input = await response.Content.ReadAsStreamAsync(upstreamCancellation);
            using var output = new MemoryStream();
            var buffer = new byte[16 * 1024];
            while (true)
            {
                var count = await input.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length,
                    maximumResponse + 1 - (int)output.Length)), upstreamCancellation);
                if (count == 0) break;
                if (output.Length + count > maximumResponse)
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                await output.WriteAsync(buffer.AsMemory(0, count), upstreamCancellation);
            }
            upstreamCancellation.ThrowIfCancellationRequested();
            body = output.ToArray();
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested &&
            ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }
    else body = await response.Content.ReadAsByteArrayAsync(context.RequestAborted);
    if (!instrumentHistory && response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        foreach (var cookie in setCookies) context.Response.Headers.Append("Set-Cookie", cookie);
    context.Response.Headers.CacheControl = "no-store";
    context.Response.StatusCode = (int)response.StatusCode;

    // Preserve the attachment contract only for the two fixed fictional report downloads.
    // Names are constants; no arbitrary upstream filename or header is accepted.
    if(response.StatusCode==System.Net.HttpStatusCode.OK&&
        string.Equals(response.Content.Headers.ContentType?.MediaType,"application/zip",StringComparison.OrdinalIgnoreCase))
    {
        if(executivePreview&&executivePreviewQuery!.EndsWith("&format=zip",StringComparison.Ordinal))
            return Results.File(body,"application/zip","rac-executive-preview.zip");
        if(path=="/api/admin/executive-report-demo"&&HttpMethods.IsGet(context.Request.Method)&&
            !context.Request.QueryString.HasValue)
            return Results.File(body,"application/zip","rac-executive-demo.zip");
    }
    return Results.Bytes(body, response.Content.Headers.ContentType?.ToString() ?? "application/json");
});
await app.RunAsync();
