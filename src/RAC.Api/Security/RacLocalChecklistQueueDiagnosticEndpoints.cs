using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Primitives;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Api.Security;

/// <summary>Blocked-by-default, aggregate-only local checklist queue diagnostic.
/// The concrete read-only reader requires both exact startup opt-ins; no worker, model or dispatch.</summary>
public static class RacLocalChecklistQueueDiagnosticEndpoints
{
    private const string Path="/api/admin/local-checklist-queue/status";
    private const string Flag="Specialists:AnaAdvisory:LocalChecklist:QueueDiagnostic:Enabled";
    private const string SqlReaderFlag="Specialists:AnaAdvisory:LocalChecklist:QueueDiagnostic:SqlReaderEnabled";
    private const int Capacity=RacLocalChecklistQueue.MaxActiveJobs;
    private static readonly TimeSpan MaxAge=TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ReadBudget=TimeSpan.FromSeconds(10);
    private sealed class BoundaryMetadata { }

    private sealed class Gate
    {
        private readonly IConfiguration configuration;
        private readonly IChangeToken startupToken;
        private readonly bool sqlReaderBound;
        private int revoked;
        internal Gate(IConfiguration configuration,bool sqlReaderBound)
        {
            this.configuration=configuration;
            this.sqlReaderBound=sqlReaderBound;
            startupToken=configuration.GetReloadToken();
            if(!Enabled())revoked=1;
        }
        private bool Enabled()=>sqlReaderBound
            ? SqlReaderRequested(configuration)
            : string.Equals(configuration[Flag],"true",StringComparison.OrdinalIgnoreCase);
        internal bool Matches()
        {
            if(Volatile.Read(ref revoked)!=0)return false;
            if(startupToken.HasChanged||!Enabled())Interlocked.Exchange(ref revoked,1);
            return Volatile.Read(ref revoked)==0;
        }
    }

    public static IServiceCollection AddRacLocalChecklistQueueDiagnostic(this IServiceCollection services,IConfiguration configuration)
    {
        // Registration is a startup-only explicit opt-in. The runtime defaults
        // remain unchanged. Grants, identity and operational approval are separate.
        var bindSqlReader=SqlReaderRequested(configuration);
        services.AddSingleton(new Gate(configuration,bindSqlReader));
        if(bindSqlReader)
            services.AddScoped<IRacLocalChecklistQueueDiagnostic,RacLocalChecklistQueueDiagnosticReader>();
        return services;
    }
    private static bool SqlReaderRequested(IConfiguration configuration)=>
        configuration[Flag]=="true"&&configuration[SqlReaderFlag]=="true";

    public static void MapRacLocalChecklistQueueDiagnostic(this IEndpointRouteBuilder endpoints)=>
        endpoints.MapGet(Path,ReadAsync).WithMetadata(new BoundaryMetadata()).RequireAuthorization("RacWalletOwner");
    internal static void UseRacLocalChecklistQueueDiagnosticBoundary(this IApplicationBuilder app)
    {
        app.Use(async (context,next)=>
        {
            if(context.GetEndpoint()?.Metadata.GetMetadata<BoundaryMetadata>() is null){await next(context);return;}
            context.Response.Headers.CacheControl="no-store";
            context.Response.OnStarting(()=>{context.Response.Headers.CacheControl="no-store";return Task.CompletedTask;});
            try{await next(context);}
            catch(Exception ex) when(IsUnavailable(ex)&&!context.Response.HasStarted&&!context.RequestAborted.IsCancellationRequested)
            {
                context.Response.Clear();context.Response.StatusCode=StatusCodes.Status503ServiceUnavailable;
                context.Response.Headers.CacheControl="no-store";
            }
        });
    }

    private static bool IsUnavailable(Exception e)=>e is SqlException or TimeoutException or InvalidOperationException or DbUpdateException or OperationCanceledException;
    private static IResult Unavailable()=>Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    private static string? Single(ClaimsIdentity identity,string type)
    {
        var claims=identity.FindAll(type).Take(2).ToArray();
        return claims.Length==1?claims[0].Value:null;
    }
    private static bool CanonicalGuid(string? value)=>Guid.TryParseExact(value,"D",out var id)&&id!=Guid.Empty&&value==id.ToString("D");
    private static bool ValidOwner(ClaimsPrincipal principal)
    {
        var identities=principal.Identities.Where(i=>i.IsAuthenticated).Take(2).ToArray();
        if(identities.Length!=1||identities[0].AuthenticationType!=RacAuthentication.Scheme)return false;
        var identity=identities[0];var name=Single(identity,ClaimTypes.Name);
        var version=Single(identity,"rac:password-version");
        Span<byte> fingerprint=stackalloc byte[32];
        return CanonicalGuid(Single(identity,ClaimTypes.NameIdentifier))&&
            CanonicalGuid(Single(identity,"rac:session-id"))&&
            Single(identity,ClaimTypes.Role)==RacRoles.Administrator&&
            name is {Length:>0 and <=256}&&!string.IsNullOrWhiteSpace(name)&&identity.Name==name&&
            version is {Length:44}&&Convert.TryFromBase64String(version,fingerprint,out var written)&&written==32&&
            Convert.ToBase64String(fingerprint)==version;
    }
    private static bool ValidSnapshot(RacLocalChecklistQueueDiagnosticSnapshot? result,DateTimeOffset now)
    {
        if(result is null||result.Pending is <0 or >Capacity||result.Running is <0 or >Capacity||
           result.ExpiredRunning<0||result.ExpiredRunning>result.Running||result.Pending+result.Running>Capacity)return false;
        var observed=result.ObservedUtc;
        return observed!=default&&observed.Offset==TimeSpan.Zero&&observed<=now&&now-observed<=MaxAge;
    }

    private static async Task<IResult> ReadAsync(HttpContext context,Gate gate)
    {
        var request=context.Request;
        var csrf=request.Headers[RacAuthentication.CsrfHeader];
        if(csrf.Count!=1||csrf[0]!="1")return Results.StatusCode(StatusCodes.Status403Forbidden);
        if(!ValidOwner(context.User))return Results.Unauthorized();
        if(!HttpMethods.IsGet(request.Method)||request.Path.Value!=Path||context.Features.Get<IHttpRequestFeature>()?.RawTarget!=Path||
           request.ContentLength>0||request.Headers.ContentEncoding.Count!=0||request.Headers.TransferEncoding.Count!=0||
           context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody==true)return Results.BadRequest();
        if(!gate.Matches())return Unavailable();

        // Resolve only after authorization and permit. No binding exists by default;
        // an enabled route alone cannot instantiate a concrete SQL reader.
        var reader=context.RequestServices.GetService<IRacLocalChecklistQueueDiagnostic>();
        if(reader is null||!gate.Matches())return Unavailable();
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        budget.CancelAfter(ReadBudget);var ct=budget.Token;
        try
        {
            var snapshot=await reader.ReadAsync(context.User,gate.Matches,ct);
            ct.ThrowIfCancellationRequested();
            if(!gate.Matches()||!ValidSnapshot(snapshot,DateTimeOffset.UtcNow))return Unavailable();
            return Results.Ok(new{scope="GLOBAL_ACTIVE_METADATA",pending=snapshot.Pending,running=snapshot.Running,
                expiredRunning=snapshot.ExpiredRunning,capacity=Capacity,remaining=Capacity-snapshot.Pending-snapshot.Running,
                observedUtc=snapshot.ObservedUtc,dispatchAuthorized=false,executionAuthorized=false,tradingAuthorized=false});
        }
        catch(UnauthorizedAccessException){return Results.Unauthorized();}
        catch(Exception e) when(IsUnavailable(e)&&!context.RequestAborted.IsCancellationRequested){return Unavailable();}
    }
}
