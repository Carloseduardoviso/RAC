using RAC.Infrastructure;
using System.Security.Claims;
using RAC.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace RAC.Api;

public sealed record RacCustodyResolutionRequest(string EvidenceDigest,string Justification);

public static class RacResearchCustodyIncidentRegistration
{
    public static IServiceCollection AddRacResearchCustodyIncidents(this IServiceCollection services,IConfiguration config)
    {
        var resolve=config.GetValue<bool>("ResearchCustody:ResolutionsEnabled",false);
        var export=config.GetValue<bool>("ResearchCustody:SnapshotExportEnabled",false);
        if(export && !resolve)throw new InvalidOperationException("Snapshot export requires custody resolutions.");
        if(!config.GetValue<bool>("ResearchCustody:IncidentsEnabled",false))
        {
            if(resolve)throw new InvalidOperationException("Resolutions require custody incidents.");
            return services;
        }
        if(new[]{"StatusEnabled","MonitorEnabled","HistoryEnabled","AlertsEnabled","ReceiptsEnabled","AdvisoryEnabled"}
            .Any(x=>!config.GetValue<bool>("ResearchCustody:"+x,false)) ||
            !config.GetValue<bool>("Specialists:AnaAdvisory:Enabled",false) ||
            !Guid.TryParse(config["ResearchCustody:AlertStreamId"],out var id) || id==Guid.Empty)
            throw new InvalidOperationException("Custody incidents require the complete advisory chain.");
        services.AddSingleton(sp=>new RacResearchCustodyIncidentInventory(sp.GetRequiredService<IDbContextFactory<RacDbContext>>(),id,resolve));
        if(resolve)services.AddSingleton<RacResearchCustodyResolutionStore>();
        if(export)services.AddSingleton(sp=>new RacResearchCustodySnapshotExport(new RacResearchCustodySnapshotReader(sp.GetRequiredService<IDbContextFactory<RacDbContext>>()),id));
        return services;
    }

    public static void MapRacResearchCustodyIncidents(this WebApplication app)
    {
        app.MapRacResearchCustodySnapshotExport();
        app.MapGet("/api/ana/research/custody-incidents",async (int? limit,HttpContext context,CancellationToken ct)=>
        {
            context.Response.Headers.CacheControl="no-store";
            var count=limit??20;
            if(count is <1 or >100)return Results.BadRequest(new{TradingAuthorized=false});
            var inventory=context.RequestServices.GetService<RacResearchCustodyIncidentInventory>();
            if(inventory is null)return Results.Json(new{State="DISABLED",TradingAuthorized=false},statusCode:503);
            try
            {
                var result=await inventory.ReadAsync(DateTimeOffset.UtcNow,ct);
                return Results.Ok(new{result.Integrity,result.ValidTransitions,OpenCount=result.OpenIncidents.Length,
                    Truncated=result.OpenIncidents.Length>count,Incidents=result.OpenIncidents.Take(count).ToArray(),ResolvedCount=result.ResolvedIncidents.Length,ResolutionsTruncated=result.ResolvedIncidents.Length>count,Resolutions=result.ResolvedIncidents.Take(count).ToArray(),TradingAuthorized=false});
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception){return Results.Json(new{State="UNAVAILABLE",TradingAuthorized=false},statusCode:503);}
        }).RequireAuthorization("RacRiskReviewer");
        app.MapPost("/api/ana/research/custody-incidents/{correlationId:guid}/resolution",async
            (Guid correlationId,RacCustodyResolutionRequest request,HttpContext context,CancellationToken ct)=>
        {
            context.Response.Headers.CacheControl="no-store";
            var identities=context.User.Identities.Where(i=>i.IsAuthenticated).ToArray();
            if(identities.Length!=1 || identities[0].AuthenticationType!=RacAuthentication.Scheme ||
                !Guid.TryParse(identities[0].FindFirst(ClaimTypes.NameIdentifier)?.Value,out var reviewer) ||
                identities[0].FindFirst(ClaimTypes.Role)?.Value is not ("Administrator" or "RiskReviewer"))
                return Results.StatusCode(403);
            var csrf=context.Request.Headers[RacAuthentication.CsrfHeader];
            if(csrf.Count!=1 || csrf[0]!="1")return Results.StatusCode(403);
            var store=context.RequestServices.GetService<RacResearchCustodyResolutionStore>();
            if(store is null)return Results.Json(new{State="DISABLED",TradingAuthorized=false},statusCode:503);
            try{return Results.Ok(await store.ResolveAsync(correlationId,request.EvidenceDigest,request.Justification,reviewer,DateTimeOffset.UtcNow,ct));}
            catch(UnauthorizedAccessException){return Results.StatusCode(403);}
            catch(ArgumentException){return Results.BadRequest(new{TradingAuthorized=false});}
            catch(InvalidOperationException){return Results.Conflict(new{TradingAuthorized=false});}
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception){return Results.Json(new{State="UNAVAILABLE",TradingAuthorized=false},statusCode:503);}
        }).RequireAuthorization("RacHumanScientificReviewer");
    }
}