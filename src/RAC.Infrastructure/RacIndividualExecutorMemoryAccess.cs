namespace RAC.Infrastructure;

// Process-local, read-only adapter. Never exposes a member-id argument to an executor.
// Not automatically registered in background workers; requires explicit composition.
internal sealed class RacIndividualExecutorMemoryAccess(
    RacCollectiveExecutorBoundary boundary,
    RacIndividualMemoryReader reader)
{
    internal Task<RacIndividualMemoryReader.Snapshot> ReadAsync(
        object? executor, int limit, CancellationToken ct)
    {
        var id = boundary.Identify(executor);
        var role = id switch
        {
            "ana" => "COORDINATION",
            "rebeca" => "RESEARCH",
            "carlos" => "RISK",
            _ => null
        };
        if (role is null)
            throw new UnauthorizedAccessException("Unrecognized executor instance.");
        return reader.ReadActiveExecutorSnapshotAsync(id!, role, limit, ct);
    }
}
