using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

public sealed class DanielTaskExecutor(
    IDbContextFactory<RacDbContext> factory,
    DanielBinancePublicClient market,
    RacAgentTaskStore tasks,
    DanielDiscoveryStore discoveries,
    DanielDiscoveryReporter reporter, RacIndividualMemoryReader? individualMemory=null)
{
    public async Task<bool> ExecuteNextAsync(CancellationToken ct)
    {
        if(individualMemory is not null)
            await new RacSpecialistExecutorMemoryAccess(this,individualMemory).ReadAsync(this,100,ct);
        var task=await tasks.ClaimAsync("daniel",ct);
        if(task is null) return false;
        var lease=task.LeaseId!.Value;
        if(task.Description!="MARKET_DISCOVERY" || task.Leader!="rebeca")
        {
            await tasks.FinishAsync(task.Id,"daniel",lease,false,ct);
            return true;
        }
        await using(var db=await factory.CreateDbContextAsync(ct))
        {
            if(!await db.DanielDiscoveries.AnyAsync(x=>x.TaskId==task.Id,ct))
            {
                var coverage=await market.ReadCoverageAsync(ct);
                var observations=coverage.Observations;
                if(coverage.ExpectedMarkets==0) throw new InvalidOperationException("Empty market universe.");
                await discoveries.SaveAsync(task.Id,lease,observations,DateTimeOffset.UtcNow,ct,coverage);
            }
        }
        var report=await reporter.CreateAsync(task.Id,ct);
        await tasks.CompleteWithReportAsync(task.Id,"daniel",lease,report,ct);
        return true;
    }
}
