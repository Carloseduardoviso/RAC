using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RAC.Infrastructure;

namespace RAC.Api;

// Registered conditionally when specialist execution is enabled.
public sealed class RacSpecialistDispatchWorker(
    RacSpecialistDispatcher dispatcher,
    RacAgentTaskStore tasks,
    ILogger<RacSpecialistDispatchWorker> logger, TimeProvider? clock = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15), clock ?? TimeProvider.System);
        do
        {
            try
            {
                var recovered = await tasks.RecoverExpiredAsync(stoppingToken);
                var dispatched = await dispatcher.DispatchAsync((clock ?? TimeProvider.System).GetUtcNow(), stoppingToken);
                if (recovered > 0 || dispatched > 0)
                    logger.LogInformation("Specialist queue: recovered {Recovered}, dispatched {Dispatched}", recovered, dispatched);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Specialist dispatch cycle failed: {ExceptionType}", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
