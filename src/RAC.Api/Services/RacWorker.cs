using System.Diagnostics.Metrics;

namespace RAC.Api.Services;

public sealed class RacWorker(RacPersistentEngine engine, ILogger<RacWorker> logger) : BackgroundService
{
    private static readonly Meter WorkerMeter = new("RAC.Worker", "1.0");
    private static readonly Counter<long> PausedTicks = WorkerMeter.CreateCounter<long>("rac.worker.paused_ticks", "{tick}");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        var pausedObserved = false;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var state = await engine.TickAsync(stoppingToken);
                    if (!state.Running && !state.RealOrdersEnabled && !state.TestnetOrdersEnabled
                        && !stoppingToken.IsCancellationRequested)
                    {
                        // Local observation only: a successful paused tick is not a market action.
                        // A diagnostic listener must never interrupt the simulation worker.
                        try
                        {
                            if (!pausedObserved)
                            {
                                pausedObserved = true;
                                logger.LogInformation("RAC_WORKER_PAUSED_TICK_OK");
                            }
                            PausedTicks.Add(1);
                        }
                        catch (Exception)
                        {
                            // An unavailable diagnostic sink does not change engine behaviour.
                        }
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception error)
                {
                    logger.LogCritical(error, "Simulador interrompido: erro na persistência ou regra de risco.");
                    break; // Never retry automatically after a storage failure.
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("RAC worker stopped.");
        }
    }
}
