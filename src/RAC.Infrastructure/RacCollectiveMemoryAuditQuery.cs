namespace RAC.Infrastructure;

// Internal audit contract, not a consumer authorization or sharing decision.
internal interface IRacCollectiveMemoryAuditQuery
{
    Task<RacCollectiveMemoryAuditReader.Snapshot?> ReadAsync(Guid memoryId,CancellationToken ct);
}

internal sealed class RacCollectiveMemoryAuditQuery(RacCollectiveMemoryAuditReader reader)
    : IRacCollectiveMemoryAuditQuery
{
    public Task<RacCollectiveMemoryAuditReader.Snapshot?> ReadAsync(Guid memoryId,CancellationToken ct)
        => reader.ReadAsync(memoryId,ct);
}
