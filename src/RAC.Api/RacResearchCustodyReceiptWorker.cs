using RAC.Infrastructure;

namespace RAC.Api;

public sealed class RacResearchCustodyReceiptWorker(RacResearchCustodyReceiptStore store,Func<bool> enabled,
    ILogger<RacResearchCustodyReceiptWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            do
            {
                foreach(var recipient in new[]{"ana","carlos"})
                {
                    try
                    {
                        if(stoppingToken.IsCancellationRequested)return;
                        if(!enabled())break;
                        var count=await store.ProcessPendingAsync(recipient,50,DateTimeOffset.UtcNow,stoppingToken);
                        if(count>0)logger.LogInformation("Custody technical receipts persisted: {Count}.",count);
                    }
                    catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){return;}
                    catch(Exception){logger.LogWarning("Custody inbox processing unavailable; retry required.");}
                }
            }while(await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
    }
}

public static class RacResearchCustodyReceiptRegistration
{
    public static IServiceCollection AddRacResearchCustodyReceipts(this IServiceCollection services,IConfiguration config)
    {
        if(!config.GetValue<bool>("ResearchCustody:ReceiptsEnabled",false))return services;
        bool Enabled()=>config.GetValue<bool>("ResearchCustody:ReceiptsEnabled",false) &&
            config.GetValue<bool>("ResearchCustody:AlertsEnabled",false) &&
            config.GetValue<bool>("ResearchCustody:HistoryEnabled",false) &&
            config.GetValue<bool>("ResearchCustody:MonitorEnabled",false) &&
            config.GetValue<bool>("ResearchCustody:StatusEnabled",false);
        if(!Enabled())throw new InvalidOperationException("Custody receipts require alert delivery.");
        services.AddSingleton<RacResearchCustodyReceiptStore>();
        services.AddHostedService(sp=>new RacResearchCustodyReceiptWorker(sp.GetRequiredService<RacResearchCustodyReceiptStore>(),
            Enabled,sp.GetRequiredService<ILogger<RacResearchCustodyReceiptWorker>>()));
        return services;
    }

    public static void MapRacResearchCustodyReceipts(this WebApplication app)
    {
        app.MapGet("/api/ana/research/custody-receipt/{noticeId:guid}",async (Guid noticeId,HttpContext context,CancellationToken ct)=>
        {
            context.Response.Headers.CacheControl="no-store";
            if(noticeId==Guid.Empty)return Results.BadRequest(new{TradingAuthorized=false});
            var store=context.RequestServices.GetService<RacResearchCustodyReceiptStore>();
            if(store is null)return Results.Json(new{State="DISABLED",TradingAuthorized=false},statusCode:503);
            try
            {
                var state=await store.ReadStatusAsync(noticeId,DateTimeOffset.UtcNow,ct);
                return state is null?Results.NotFound():Results.Ok(state);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception){return Results.Json(new{State="UNAVAILABLE",TradingAuthorized=false},statusCode:503);}
        }).RequireAuthorization("RacRiskReviewer");
    }
}