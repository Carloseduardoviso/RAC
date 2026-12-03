using Microsoft.EntityFrameworkCore;
using RAC.Application;

namespace RAC.Infrastructure;

// Optional read-only memory preflight before Ana's existing advisory cycle.
// No trading permission, memory-driven decisions, or agent activation is introduced.
public sealed class RacAnaMemoryAwareAdvisoryCycle(
    RacAnaAdvisoryCycle advisory,
    IDbContextFactory<RacDbContext> factory,
    Action<int, int>? onMemoryRead = null)
{
    public async Task<RacAnaAdvisoryResult> RunAsync(
        DateTimeOffset now, TimeSpan maxAge, CancellationToken ct)
    {
        var access = new RacIndividualExecutorMemoryAccess(
            new RacCollectiveExecutorBoundary(advisory),
            new RacIndividualMemoryReader(factory));
        var snapshot = await access.ReadAsync(advisory, 100, ct);
        // Only counts leave this scope: raw messages and tasks are not logged or passed
        // into decisions. Any authorization/SQL failure aborts before the advisory writes.
        onMemoryRead?.Invoke(snapshot.Messages.Count, snapshot.Tasks.Count);
        return await advisory.RunAsync(now, maxAge, ct);
    }
}
