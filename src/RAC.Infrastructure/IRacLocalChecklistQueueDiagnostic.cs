using System.Security.Claims;

namespace RAC.Infrastructure;

/// <summary>Read-only diagnostic contract for the single global metadata queue.
/// No implementation, permissions or operational registration is provided.</summary>
public interface IRacLocalChecklistQueueDiagnostic
{
    // Implementations must revalidate the authenticated owner/session and permit
    // before and after a bounded read; never access prompt, model, digest or lease ID.
    Task<RacLocalChecklistQueueDiagnosticSnapshot> ReadAsync(ClaimsPrincipal principal,Func<bool> stillPermitted,CancellationToken ct);
}

public sealed record RacLocalChecklistQueueDiagnosticSnapshot(int Pending,int Running,int ExpiredRunning,DateTimeOffset ObservedUtc);
