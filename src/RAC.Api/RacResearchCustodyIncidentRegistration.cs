using RAC.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace RAC.Api;

public static class RacResearchCustodyIncidentRegistration
{
    public static IServiceCollection AddRacResearchCustodyIncidents(this IServiceCollection services,IConfiguration config)
    {
        if(!config.GetValue<bool>("ResearchCustody:IncidentsEnabled",false))return services;
        if(new[]{"StatusEnabled","MonitorEnabled","HistoryEnabled","AlertsEnabled","ReceiptsEnabled","AdvisoryEnabled"}
            .Any(x=>!config.GetValue<bool>("ResearchCustody:"+x,false)) ||
            !config.GetValue<bool>("Specialists:AnaAdvisory:Enabled",false) ||
            !Guid.TryParse(config["ResearchCustody:AlertStreamId"],out var id) || id==Guid.Empty)
            throw new InvalidOperationException("Custody incidents require the complete advisory chain.");
        services.AddSingleton(sp=>new RacResearchCustodyIncidentInventory(sp.GetRequiredService<IDbContextFactory<RacDbContext>>(),id));
        return services;
    }

    public static void MapRacResearchCustodyIncidents(this WebApplication app)
    {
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
                    Truncated=result.OpenIncidents.Length>count,Incidents=result.OpenIncidents.Take(count).ToArray(),TradingAuthorized=false});
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception){return Results.Json(new{State="UNAVAILABLE",TradingAuthorized=false},statusCode:503);}
        }).RequireAuthorization("RacRiskReviewer");
    }
}