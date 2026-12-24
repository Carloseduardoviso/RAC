using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Primitives;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api.Security;

/// <summary>Candidate-only, manually acknowledged local receipts. No Program mapping,
/// runtime permissions, source grants, content, embeddings or retrieval.</summary>
public static class RacKnowledgeReceiptTransportEndpoints
{
    private const string Path="/api/admin/brain/knowledge-receipts";
    private const string Flag="Brain:KnowledgeReceiptTransport:Enabled";
    private const int MaximumBody=1024;

    private sealed class Gate
    {
        private readonly IConfiguration configuration;
        private readonly IChangeToken startupToken;
        private int revoked;
        internal Gate(IConfiguration configuration)
        {
            this.configuration=configuration;
            startupToken=configuration.GetReloadToken();
            if(!Enabled(configuration))revoked=1;
        }
        private static bool Enabled(IConfiguration cfg)=>string.Equals(cfg[Flag],"true",StringComparison.Ordinal);
        internal bool Matches()
        {
            if(Volatile.Read(ref revoked)!=0)return false;
            if(startupToken.HasChanged||!Enabled(configuration))Interlocked.Exchange(ref revoked,1);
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
        MaxDepth=3
    };
    private sealed record DeclareRequest(string MemoryId,string ReviewerUserId,string RightsEvidenceSha256,
        string CustodyEvidenceSha256,string ExpiresUtc,bool DeclarationAcknowledged);
    private sealed record BindRequest(string DeclarationId,string MemoryId,bool DeclarationAcknowledged);
    private sealed record ReviewRequest(string DeclarationId,string MemoryId,string RightsEvidenceSha256,
        string CustodyEvidenceSha256,bool Approved,bool DeclarationAcknowledged);

    // Deliberately not invoked from Program.cs or its default security pipeline.
    // Candidate tests opt in to registration, boundary and mapping explicitly.
    public static IServiceCollection AddRacKnowledgeReceiptTransport(this IServiceCollection services,IConfiguration configuration)
    {
        services.AddSingleton(new Gate(configuration));
        services.AddScoped(provider=>new RacKnowledgeReceiptTransport(
            provider.GetRequiredService<IDbContextFactory<RacDbContext>>(),TimeProvider.System));
        return services;
    }
    public static IApplicationBuilder UseRacKnowledgeReceiptBoundary(this IApplicationBuilder app)
    {
        app.Use(async (context,next)=>
        {
            if(!context.Request.Path.StartsWithSegments(new PathString(Path),StringComparison.OrdinalIgnoreCase))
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
            try{await next(context);}
            catch(Exception ex) when(IsUnavailable(ex)&&!context.Response.HasStarted&&!context.RequestAborted.IsCancellationRequested)
            {
                context.Response.Clear();
                context.Response.StatusCode=StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.CacheControl="no-store";
            }
        });
        return app;
    }
    public static void MapRacKnowledgeReceiptTransport(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(Path+"/declare",DeclareAsync).RequireAuthorization("RacWalletOwner");
        endpoints.MapPost(Path+"/inspect",InspectAsync).RequireAuthorization("RacWalletOwner");
        endpoints.MapPost(Path+"/review",ReviewAsync).RequireAuthorization("RacRiskReviewer");
        endpoints.MapPost(Path+"/revoke",RevokeAsync).RequireAuthorization("RacWalletOwner");
    }

    private static bool IsUnavailable(Exception ex)=>ex is SqlException or TimeoutException or InvalidOperationException or DbUpdateException;
    private static IResult Unavailable()=>Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    private static Guid Id(string? value)
    {
        if(!Guid.TryParseExact(value,"D",out var id)||id==Guid.Empty||value!=id.ToString("D"))
            throw new ArgumentException("Canonical knowledge receipt identity required.");
        return id;
    }
    private static DateTimeOffset Expires(string? value)
    {
        if(!DateTimeOffset.TryParseExact(value,"O",CultureInfo.InvariantCulture,DateTimeStyles.None,out var result)||
           result.Offset!=TimeSpan.Zero||result.ToString("O",CultureInfo.InvariantCulture)!=value)
            throw new ArgumentException("Canonical UTC expiry required.");
        return result;
    }
    private static bool JsonContentType(HttpRequest request)
    {
        if(!MediaTypeHeaderValue.TryParse(request.ContentType,out var type)||
           !string.Equals(type.MediaType,"application/json",StringComparison.OrdinalIgnoreCase))return false;
        return type.Parameters.Count==0||type.Parameters.Count==1&&
            string.Equals(type.Parameters.First().Name,"charset",StringComparison.OrdinalIgnoreCase)&&
            string.Equals(type.CharSet?.Trim('"'),"utf-8",StringComparison.OrdinalIgnoreCase);
    }
    private static void Manual(bool acknowledged)
    {
        if(!acknowledged)throw new ArgumentException("Explicit inert declaration acknowledgement required.");
    }
    private static async Task<IResult> HandleAsync<T>(HttpContext http,Gate gate,string path,bool reviewer,
        Func<T,Task<RacKnowledgeReceiptTransport.Receipt>> action,CancellationToken ct) where T:class
    {
        // The existing RiskReviewer policy also admits administrators. The receipt
        // requires the exact reviewer role; store then binds the precise actor/session.
        if(reviewer&&!http.User.IsInRole(RacRoles.RiskReviewer))return Results.StatusCode(StatusCodes.Status403Forbidden);
        var csrf=http.Request.Headers[RacAuthentication.CsrfHeader];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        if(!gate.Matches())return Unavailable();
        var request=http.Request;
        if(request.PathBase.HasValue||request.Path.Value!=path||
            http.Features.Get<IHttpRequestFeature>()?.RawTarget!=path||
            request.Headers.ContentEncoding.Count!=0||request.Headers.TransferEncoding.Count!=0)
            return Results.BadRequest();
        if(!JsonContentType(request))return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if(request.ContentLength is null or <=0)return Results.BadRequest();
        if(request.ContentLength>MaximumBody)return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        var buffer=new byte[MaximumBody+1];
        try
        {
            var used=0;
            while(used<buffer.Length)
            {
                var read=await request.Body.ReadAsync(buffer.AsMemory(used),ct);
                if(read==0)break;
                used+=read;
            }
            if(used>MaximumBody)return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            if(used!=request.ContentLength)return Results.BadRequest();
            var payload=JsonSerializer.Deserialize<T>(buffer.AsSpan(0,used),Strict);
            if(payload is null)return Results.BadRequest();
            if(!gate.Matches())return Unavailable();
            var result=await action(payload);
            if(!gate.Matches())return Unavailable();
            // A local declaration receipt cannot certify rights, custody or authority.
            return Results.Ok(new
            {
                id=result.Id,status=result.Status,scopeVerified=false,licenseVerified=false,
                reviewerIdentityVerified=false,canPersistEmbedding=false,canRetrieve=false,tradingAuthorized=false
            });
        }
        catch(UnauthorizedAccessException){return Results.Unauthorized();}
        catch(RacKnowledgeReceiptTransport.ReceiptConflictException){return Results.StatusCode(StatusCodes.Status409Conflict);}
        catch(Exception ex) when(ex is ArgumentException or JsonException){return Results.BadRequest();}
        catch(Exception ex) when(IsUnavailable(ex)&&!ct.IsCancellationRequested){return Unavailable();}
        finally{Array.Clear(buffer);}
    }

    private static Task<IResult> DeclareAsync(HttpContext http,Gate gate,RacKnowledgeReceiptTransport transport,CancellationToken ct)=>
        HandleAsync<DeclareRequest>(http,gate,Path+"/declare",false,p=>
        {
            Manual(p.DeclarationAcknowledged);
            return transport.DeclareAsync(http.User,Id(p.MemoryId),Id(p.ReviewerUserId),p.RightsEvidenceSha256,p.CustodyEvidenceSha256,
                Expires(p.ExpiresUtc),ct,gate.Matches);
        },ct);
    private static Task<IResult> InspectAsync(HttpContext http,Gate gate,RacKnowledgeReceiptTransport transport,CancellationToken ct)=>
        HandleAsync<BindRequest>(http,gate,Path+"/inspect",false,p=>
        {
            Manual(p.DeclarationAcknowledged);
            return transport.InspectAsync(http.User,Id(p.DeclarationId),Id(p.MemoryId),ct,gate.Matches);
        },ct);
    private static Task<IResult> ReviewAsync(HttpContext http,Gate gate,RacKnowledgeReceiptTransport transport,CancellationToken ct)=>
        HandleAsync<ReviewRequest>(http,gate,Path+"/review",true,p=>
        {
            Manual(p.DeclarationAcknowledged);
            return transport.ReviewAsync(http.User,Id(p.DeclarationId),Id(p.MemoryId),p.RightsEvidenceSha256,p.CustodyEvidenceSha256,
                p.Approved,ct,gate.Matches);
        },ct);
    private static Task<IResult> RevokeAsync(HttpContext http,Gate gate,RacKnowledgeReceiptTransport transport,CancellationToken ct)=>
        HandleAsync<BindRequest>(http,gate,Path+"/revoke",false,p=>
        {
            Manual(p.DeclarationAcknowledged);
            return transport.RevokeAsync(http.User,Id(p.DeclarationId),Id(p.MemoryId),ct,gate.Matches);
        },ct);
}
