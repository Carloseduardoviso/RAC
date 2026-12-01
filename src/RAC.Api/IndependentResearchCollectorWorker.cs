using RAC.Infrastructure;
namespace RAC.Api;

// Opt-in research-only worker. Sequential cycles; persisted evidence enables restart.
public sealed class IndependentResearchCollectorWorker(IndependentResearchCollector collector,ILogger<IndependentResearchCollectorWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(30));
        do
        {
            try
            {
                var count=await collector.CollectAsync(stoppingToken);
                logger.LogInformation("Independent research collection cycle saved {Count} evidence records.",count);
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){return;}
            catch(Exception ex){logger.LogWarning("Independent research collection deferred: {FailureType}",ex.GetType().Name);}
        }while(await timer.WaitForNextTickAsync(stoppingToken));
    }
}
