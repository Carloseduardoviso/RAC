using Microsoft.EntityFrameworkCore;
using RAC.Infrastructure;

namespace RAC.Api.Security;

// Recovers expired temporary agent activation leases across API restarts.
// Authentication independently rejects expired leases immediately.
public sealed class RacAgentHomologationExpiryWorker(
    IServiceScopeFactory scopes, ILogger<RacAgentHomologationExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "RAC agent homologation lease cleanup failed"); }

            try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    public async Task SweepAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<RacAgentHomologationStore>();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<RacDbContext>>();
        await using var db = await factory.CreateDbContextAsync(ct);
        var active = await db.OrganizationMembers.AsNoTracking()
            .Where(x => (x.Id == "ana" || x.Id == "rebeca" || x.Id == "carlos") && x.State == "ACTIVE")
            .Select(x => x.Id).ToListAsync(ct);
        foreach (var id in active)
        {
            var expires = await store.ActiveUntilAsync(id, ct);
            if (expires is null || expires > DateTimeOffset.UtcNow) continue;
            if (await store.ExpireIfDueAsync(id, ct))
                logger.LogInformation("RAC agent {AgentId} returned to REGISTERED after homologation lease expiry", id);
        }
    }
}
