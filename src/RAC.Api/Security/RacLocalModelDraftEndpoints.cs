using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Primitives;
using RAC.Infrastructure;

namespace RAC.Api.Security;

/// <summary>Inert, owner-only draft declarations. This endpoint never contacts a model,
/// activates a configuration, changes a runtime permit or returns private pins.</summary>
public static class RacLocalModelDraftEndpoints
{
    private const string Path="/api/admin/local-model-drafts";
    private const string HistoryPath=Path+"/history";
    private const string Flag="Specialists:AnaAdvisory:LocalChecklist:DraftManagement:Enabled";
    private const string EndpointKey="Specialists:AnaAdvisory:LocalChecklist:Endpoint";
    private const int MaximumBody=8192;
    private const int PageSize=20;
    private sealed class BoundaryMetadata { }

    private sealed class Gate
    {
        private readonly IConfiguration configuration;
        private readonly IChangeToken startupToken;
        private int revoked;
        internal string? Endpoint {get;}
        internal Gate(IConfiguration configuration)
        {
            this.configuration=configuration;
            startupToken=configuration.GetReloadToken();
            Endpoint=configuration[EndpointKey];
            if(!Enabled(configuration)||!RacLocalModelDraftStore.IsAuthorizedEndpoint(Endpoint))
                revoked=1;
        }
        private static bool Enabled(IConfiguration configuration)=>
            string.Equals(configuration[Flag],"true",StringComparison.OrdinalIgnoreCase);
        internal bool Matches()
        {
            if(Volatile.Read(ref revoked)!=0)return false;
            if(startupToken.HasChanged||!Enabled(configuration)||
                !string.Equals(Endpoint,configuration[EndpointKey],StringComparison.Ordinal))
                Interlocked.Exchange(ref revoked,1);
            return Volatile.Read(ref revoked)==0;
        }
    }

    private static readonly JsonSerializerOptions Strict=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive=false,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false,
        RespectRequiredConstructorParameters=true,
        MaxDepth=5
    };
    private sealed record WireRequest(string RequestId,long ExpectedRevision,string Operation,
        IReadOnlyList<RacLocalModelDraftStore.DraftModel> Models);

    public static IServiceCollection AddRacLocalModelDraftManagement(this IServiceCollection services,IConfiguration configuration)
    {
        services.AddSingleton(new Gate(configuration));
        services.AddScoped<RacLocalModelDraftStore>();
        return services;
    }

    public static void MapRacLocalModelDraftManagement(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(HistoryPath,ReadAsync).WithMetadata(new BoundaryMetadata()).RequireAuthorization("RacWalletOwner");
        endpoints.MapPost(Path,SaveAsync).WithMetadata(new BoundaryMetadata()).RequireAuthorization("RacWalletOwner");
    }

    // Before authentication: no-store on challenges and SQL/session validation failures.
    internal static void UseRacLocalModelDraftBoundary(this IApplicationBuilder app)
    {
        app.Use(async (context,next)=>
        {
            if(context.GetEndpoint()?.Metadata.GetMetadata<BoundaryMetadata>() is null)
            {
                await next(context);
                return;
            }
            context.Response.Headers.CacheControl="no-store";
            context.Response.OnStarting(()=>
            {
                context.Response.Headers.CacheControl="no-store";
                return Task.CompletedTask;
            });
            try {await next(context);}
            catch(Exception ex) when(IsUnavailable(ex)&&!context.Response.HasStarted&&!context.RequestAborted.IsCancellationRequested)
            {
                context.Response.Clear();
                context.Response.StatusCode=StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.CacheControl="no-store";
            }
        });
    }

    private static bool IsUnavailable(Exception ex)=>ex is SqlException or TimeoutException or InvalidOperationException or DbUpdateException;
    private static IResult Unavailable()=>Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    private static bool Csrf(HttpRequest request)
    {
        var csrf=request.Headers[RacAuthentication.CsrfHeader];
        return csrf.Count==1&&csrf[0]=="1";
    }
    private static bool EncodedOrChunked(HttpRequest request)=>
        request.Headers.ContentEncoding.Count!=0||request.Headers.TransferEncoding.Count!=0;
    private static bool JsonContentType(HttpRequest request)
    {
        if(!MediaTypeHeaderValue.TryParse(request.ContentType,out var type)||
           !string.Equals(type.MediaType,"application/json",StringComparison.OrdinalIgnoreCase))return false;
        if(type.Parameters.Count==0)return true;
        return type.Parameters.Count==1&&string.Equals(type.Parameters.First().Name,"charset",StringComparison.OrdinalIgnoreCase)&&
            string.Equals(type.CharSet?.Trim('"'),"utf-8",StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<IResult> ReadAsync(HttpContext http,Gate gate,RacLocalModelDraftStore store,CancellationToken ct)
    {
        if(!Csrf(http.Request))return Results.StatusCode(StatusCodes.Status403Forbidden);
        if(!gate.Matches())return Unavailable();
        var raw=http.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if(http.Request.Path.Value!=HistoryPath||raw is null||EncodedOrChunked(http.Request)||
           http.Request.ContentLength>0||http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody==true)
            return Results.BadRequest();
        long after=0;
        if(raw!=HistoryPath)
        {
            var prefix=HistoryPath+"?after=";
            if(!raw.StartsWith(prefix,StringComparison.Ordinal)||raw.Length>prefix.Length+3||
                !long.TryParse(raw.AsSpan(prefix.Length),NumberStyles.None,CultureInfo.InvariantCulture,out after)||
                after is <0 or >256||raw!=prefix+after.ToString(CultureInfo.InvariantCulture))
                return Results.BadRequest();
        }
        try
        {
            var items=await store.HistorySessionAsync(http.User,after,PageSize,ct,gate.Matches);
            if(!gate.Matches())return Unavailable();
            long? next=items.Count==PageSize&&items[^1].Revision<256?items[^1].Revision:null;
            return Results.Ok(new{items,nextAfterRevision=next});
        }
        catch(UnauthorizedAccessException){return Results.Unauthorized();}
        catch(ArgumentException){return Results.BadRequest();}
        catch(Exception ex) when(IsUnavailable(ex)&&!ct.IsCancellationRequested){return Unavailable();}
    }

    private static async Task<IResult> SaveAsync(HttpContext http,Gate gate,RacLocalModelDraftStore store,CancellationToken ct)
    {
        if(!Csrf(http.Request))return Results.StatusCode(StatusCodes.Status403Forbidden);
        if(!gate.Matches())return Unavailable();
        if(http.Request.Path.Value!=Path||http.Features.Get<IHttpRequestFeature>()?.RawTarget!=Path||
           EncodedOrChunked(http.Request))return Results.BadRequest();
        if(!JsonContentType(http.Request))return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if(http.Request.ContentLength>MaximumBody)return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        var buffer=new byte[MaximumBody+1];
        var used=0;
        try
        {
            while(used<buffer.Length)
            {
                var read=await http.Request.Body.ReadAsync(buffer.AsMemory(used),ct);
                if(read==0)break;
                used+=read;
            }
            if(used>MaximumBody)return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var request=JsonSerializer.Deserialize<WireRequest>(buffer.AsSpan(0,used),Strict);
            if(request is null||!Guid.TryParseExact(request.RequestId,"D",out var id)||id==Guid.Empty||
               request.RequestId!=id.ToString("D"))return Results.BadRequest();
            var draft=new RacLocalModelDraftStore.DraftRequest(id,request.ExpectedRevision,request.Operation,request.Models);
            var result=await store.SaveSessionAsync(http.User,draft,gate.Endpoint!,ct,gate.Matches);
            if(!gate.Matches())return Unavailable();
            return Results.Ok(result);
        }
        catch(UnauthorizedAccessException){return Results.Unauthorized();}
        catch(RacLocalModelDraftStore.DraftConflictException){return Results.StatusCode(StatusCodes.Status409Conflict);}
        catch(Exception ex) when(ex is ArgumentException or JsonException){return Results.BadRequest();}
        catch(Exception ex) when(IsUnavailable(ex)&&!ct.IsCancellationRequested){return Unavailable();}
        finally{Array.Clear(buffer);}
    }
}
