using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Security;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api;

/// <summary>Owner-only synthetic rehearsal of the local Ana checklist adapter.
/// Only read-only owner session verification; no worker, real message reader, arbitrary prompt or financial operation.
/// </summary>
internal static class RacAnaLocalChecklistEndpoints
{
    internal const string Prefix = "Specialists:AnaAdvisory:LocalChecklist:";
    private const string Path = "/api/ana/local-checklist/rehearsal";
    private const string ReadinessPath = "/api/ana/local-checklist/readiness";
    private const string RegistryPath = "/api/ana/local-checklist/registry";
    private const int MaximumBodyBytes = 256;
    private const string Mode = "SYNTHETIC_PAPER";
    private static readonly JsonSerializerOptions InputOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 4
    };

    private sealed record Request(string Mode, string Scenario);
    private sealed class SessionBoundaryMetadata { }

    internal static bool Enabled(IConfiguration config) =>
        string.Equals(config[Prefix + "Enabled"], "true", StringComparison.OrdinalIgnoreCase);

    internal static void AddRacAnaLocalChecklist(IServiceCollection services, IConfiguration configuration)
    {
        if (!Enabled(configuration)) return;
        // Capture only explicitly declared settings. No connection or model lookup at
        // registration; lazy factory owns/disposes one shared gateway when requested.
        var endpoint = configuration[Prefix + "Endpoint"] ?? "";
        var registry = RacLocalChecklistModelRegistry.Read(configuration);
        if (registry is null) return;
        services.TryAddSingleton(_ => new Runtime(endpoint, registry));
        services.TryAddScoped<IRacAnaChecklistSessionVerifier,RacAnaChecklistSessionVerifier>();
    }

    internal static void MapRacAnaLocalChecklist(IEndpointRouteBuilder app)
    {
        app.MapPost(Path, RehearseAsync).WithMetadata(new SessionBoundaryMetadata()).RequireAuthorization("RacWalletOwner");
        app.MapGet(ReadinessPath, ReadinessAsync).WithMetadata(new SessionBoundaryMetadata()).RequireAuthorization("RacWalletOwner");
        app.MapGet(RegistryPath, RegistryView).WithMetadata(new SessionBoundaryMetadata()).RequireAuthorization("RacWalletOwner");
    }

    private static bool IsExactOwner(HttpContext http)=>RacAnaChecklistSessionVerifier.ExactOwner(http.User) is not null;

    private static bool SessionUnavailable(Exception ex)=>ex is SqlException or TimeoutException or InvalidOperationException or DbUpdateException or OperationCanceledException;

    internal static void UseSessionBoundary(IApplicationBuilder app)
    {
        app.Use(async (context,next)=>
        {
            if(context.GetEndpoint()?.Metadata.GetMetadata<SessionBoundaryMetadata>() is null){await next(context);return;}
            context.Response.Headers.CacheControl="no-store";
            context.Response.OnStarting(()=>{context.Response.Headers.CacheControl="no-store";return Task.CompletedTask;});
            try{await next(context);}
            catch(Exception ex) when(SessionUnavailable(ex)&&!context.Response.HasStarted&&!context.RequestAborted.IsCancellationRequested)
            {
                context.Response.Clear();context.Response.StatusCode=StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.CacheControl="no-store";
            }
        });
    }

    private static async Task<IResult?> SessionFenceAsync(HttpContext http,CancellationToken ct)
    {
        if(!IsExactOwner(http))return Results.Unauthorized();
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var verifier=http.RequestServices.GetService<IRacAnaChecklistSessionVerifier>();
            if(verifier is null)return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            var current=await verifier.IsCurrentAsync(http.User,budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            return current?null:Results.Unauthorized();
        }
        catch(Exception ex) when(SessionUnavailable(ex)&&!ct.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static Runtime? ResolveRuntime(HttpContext http,IConfiguration configuration)
    {
        // Disabled-at-start, revoked or changed configuration never reuses an old runtime.
        if(!Enabled(configuration))return null;
        try
        {
            var runtime=http.RequestServices.GetService<Runtime>();
            return runtime is not null&&runtime.Matches(configuration)?runtime:null;
        }
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException){return null;}
    }

    // Consultative declaration only. The runtime constructor validates the exact
    // endpoint and selected pin but the registry view performs no local network I/O.
    private static async Task<IResult> RegistryView(HttpContext http,IConfiguration configuration,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(!IsExactOwner(http))return Results.Unauthorized();
        var csrf=http.Request.Headers[RacAuthentication.CsrfHeader];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        if(http.Request.QueryString.HasValue||
           http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()?.RawTarget!=RegistryPath||
           http.Request.ContentLength is >0||
           http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody==true)
            return Results.BadRequest();
        var reload=configuration.GetReloadToken();
        var runtime=ResolveRuntime(http,configuration);
        if(runtime is null)return Unavailable();
        var projection=runtime.RegistryProjection();
        if(await SessionFenceAsync(http,ct) is { } denied)return denied;
        if(!IsExactOwner(http))return Results.Unauthorized();
        if(reload.HasChanged||!runtime.Matches(configuration))return Unavailable();
        return Results.Json(projection);
    }

    private static async Task<IResult> ReadinessAsync(HttpContext http,IConfiguration configuration,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="no-store";
        if(!IsExactOwner(http))return Results.Unauthorized();
        // Although read-only, this GET contacts a local service. Prevent a cross-site
        // resource load from consuming the shared gateway slot.
        var csrf=http.Request.Headers[RacAuthentication.CsrfHeader];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        if(http.Request.QueryString.HasValue||
           !string.Equals(http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()?.RawTarget,
               ReadinessPath,StringComparison.Ordinal)||
           http.Request.ContentLength is >0||
           http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody==true)
            return Results.BadRequest(new{error="Invalid local model readiness request."});
        var reload=configuration.GetReloadToken();
        var runtime=ResolveRuntime(http,configuration);
        if(runtime is null)return ReadinessUnavailable();
        if(await SessionFenceAsync(http,ct) is { } denied)return denied;
        if(reload.HasChanged||!runtime.Matches(configuration))return ReadinessUnavailable();
        var result=await runtime.ProbeAsync(ct);
        if(await SessionFenceAsync(http,ct) is { } revoked)return revoked;
        if(reload.HasChanged||!runtime.Matches(configuration))return ReadinessUnavailable();
        var code=result.Status switch
        {
            "MODEL_REPORTED_MATCH"=>StatusCodes.Status200OK,
            "BUSY"=>StatusCodes.Status429TooManyRequests,
            "INVALID_RESPONSE"=>StatusCodes.Status502BadGateway,
            _=>StatusCodes.Status503ServiceUnavailable
        };
        return Results.Json(result,statusCode:code);
    }

    private static IResult ReadinessUnavailable()=>Results.Json(
        new RacLocalOllamaGateway.ReadinessResult("UNAVAILABLE",null),
        statusCode:StatusCodes.Status503ServiceUnavailable);

    private static async Task<IResult> RehearseAsync(HttpContext http, IConfiguration configuration, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        // Reuse the existing RacSession owner policy; do not trust a caller-supplied
        // owner ID, role, account, task, endpoint, model or prompt.
        if(!IsExactOwner(http))return Results.Unauthorized();

        if (!Enabled(configuration)) return Unavailable();
        if (http.Request.QueryString.HasValue ||
            !string.Equals(http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()?.RawTarget,
                Path, StringComparison.Ordinal))
            return Invalid();
        if (!http.Request.HasJsonContentType())
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (http.Request.ContentLength > MaximumBodyBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        Request? request;
        var buffer = new byte[MaximumBodyBytes + 1];
        try
        {
            int used = 0;
            while (used < buffer.Length)
            {
                var count = await http.Request.Body.ReadAsync(buffer.AsMemory(used), ct);
                if (count == 0) break;
                used += count;
            }
            if (used > MaximumBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            request = JsonSerializer.Deserialize<Request>(buffer.AsSpan(0, used), InputOptions);
        }
        catch (JsonException) { return Invalid(); }
        finally { Array.Clear(buffer); }

        if (request is null || request.Mode != Mode || request.Scenario is not
            ("COMPLETE_DECLARED" or "RISK_NOTICE" or "MALFORMED_REPORT" or "INCOMPLETE"))
            return Invalid();

        var reload=configuration.GetReloadToken();
        var runtime=ResolveRuntime(http,configuration);
        if(runtime is null)return Unavailable();
        if(await SessionFenceAsync(http,ct) is { } denied)return denied;
        if(reload.HasChanged||!runtime.Matches(configuration))return Unavailable();
        var result = await runtime.RunAsync(request.Scenario, ct);
        if(await SessionFenceAsync(http,ct) is { } revoked)return revoked;
        if(reload.HasChanged||!runtime.Matches(configuration))return Unavailable();
        var statusCode = result.Status switch
        {
            "LOCAL_REVIEW_CHECKLIST" or "DETERMINISTIC_BLOCKED" or "MALFORMED_CURRENT_EVIDENCE" or
                "STRUCTURED_EVIDENCE_REQUIRED" => StatusCodes.Status200OK,
            "LOCAL_RESPONSE_REJECTED" or "LOCAL_RESPONSE_TIME_INVALID" => StatusCodes.Status502BadGateway,
            "LOCAL_INFERENCE_UNAVAILABLE" when result.GatewayStatus == "BUSY" => StatusCodes.Status429TooManyRequests,
            _ => StatusCodes.Status503ServiceUnavailable
        };

        return Results.Json(new
        {
            Mode, request.Scenario, result.Status, result.DeterministicStatus, result.AdvisorySha256,
            result.ReviewFocus, result.Receipt, result.GatewayStatus, result.ExecutionAuthorized,
            result.TradingAuthorized, result.PromptActivationAuthorized, result.SemanticTruthVerified,
            result.IndependentReviewVerified, result.ExternalTokens
        }, statusCode: statusCode);
    }

    private static IResult Invalid() => Results.BadRequest(new { error = "Invalid synthetic local checklist rehearsal." });
    private static IResult Unavailable() => Results.Json(new { error = "Local checklist unavailable." },
        statusCode: StatusCodes.Status503ServiceUnavailable);

    private sealed class Runtime : IDisposable
    {
        private static readonly Guid TaskId = new("90909090-0000-0000-0000-000000000001");
        private static readonly Guid Source = new("90909090-0000-0000-0000-000000000002");
        private static readonly Guid Rebeca = new("90909090-0000-0000-0000-000000000003");
        private static readonly Guid Carlos = new("90909090-0000-0000-0000-000000000004");
        private static readonly Guid Lucas = new("90909090-0000-0000-0000-000000000005");

        private readonly string endpoint;
        private readonly RacLocalChecklistModelRegistry registry;
        private readonly RacLocalOllamaGateway gateway;
        private readonly RacLocalAdvisoryService service;

        public Runtime(string endpoint, RacLocalChecklistModelRegistry registry)
        {
            this.endpoint = endpoint;
            this.registry = registry;
            gateway = new(endpoint, registry.Pins(), TimeSpan.FromSeconds(10), 1024, 128);
            service = new(gateway, registry.SelectedModel);
        }

        public bool Matches(IConfiguration config) => Enabled(config) &&
            config[Prefix + "Endpoint"] == endpoint &&
            registry.Equivalent(RacLocalChecklistModelRegistry.Read(config));

        public object RegistryProjection()=>registry.Projection();

        public Task<RacLocalOllamaGateway.ReadinessResult> ProbeAsync(CancellationToken ct)=>
            gateway.ProbeApprovedModelAsync(registry.SelectedModel,ct);
        public Task<RacLocalAdvisoryService.Result> RunAsync(string scenario, CancellationToken ct)
        {
            var created = DateTimeOffset.UtcNow.AddSeconds(-1);
            var risk = scenario == "RISK_NOTICE";
            string Envelope(string schema, string status) => JsonSerializer.Serialize(new
            {
                Schema = schema, Mode = "RESEARCH_ONLY", TradingAuthorized = false, HumanReviewRequired = true,
                Status = status, EvidenceIds = new[]{ Source }, Reasons = new[]{ "SYNTHETIC_CHECKLIST_REHEARSAL" }
            });
            var messages = new List<RacAgentMessage>
            {
                new(Rebeca, TaskId, "rebeca", "ana", RacMessageKind.Report,
                    Envelope("REBECA_MARKET_V1", "HUMAN_REVIEW_REQUIRED"), created),
                new(Carlos, TaskId, "carlos", "ana", risk ? RacMessageKind.RiskNotice : RacMessageKind.Report,
                    Envelope("CARLOS_FINANCIAL_V1", risk ? "RISK_LOCKED" : "HUMAN_REVIEW_REQUIRED"), created)
            };
            if (scenario != "INCOMPLETE")
                messages.Add(new(Lucas, TaskId, "lucas", "ana", RacMessageKind.Report, "SYNTHETIC_HEALTH_ONLY", created));
            if (scenario == "MALFORMED_REPORT")
                messages.Add(new(Guid.Empty, TaskId, "rebeca", "ana", RacMessageKind.Report, "", created));
            return service.ReviewAsync([TaskId], messages, TimeSpan.FromMinutes(5), ct);
        }

        public void Dispose() => gateway.Dispose();
    }
}
