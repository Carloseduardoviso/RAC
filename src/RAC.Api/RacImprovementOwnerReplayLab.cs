namespace RAC.Api;

// Process-local laboratory only; never use as a distributed or durable replay store.
public sealed class RacImprovementOwnerReplayLab
{
    public enum Outcome { InvalidSignature, Recorded, DuplicateRequest, CapacityReached }

    private readonly object _gate = new();
    private readonly HashSet<Guid> _recorded = new();
    private readonly int _capacity;

    public RacImprovementOwnerReplayLab(int capacity = 1024)
    {
        if (capacity is < 1 or > 100_000)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    public Outcome TryRecord(RacImprovementOwnerSignature.Statement statement,
        Guid expectedSignerId, byte[] pinnedPublicKeySpki, byte[] signature, DateTimeOffset now)
    {
        // Invalid evidence never reserves a request ID. A valid signature is not authorization.
        if (!RacImprovementOwnerSignature.Verify(statement, expectedSignerId,
                pinnedPublicKeySpki, signature, now).SignatureMatchesPinnedKey)
            return Outcome.InvalidSignature;

        lock (_gate)
        {
            if (_recorded.Contains(statement.RequestId))
                return Outcome.DuplicateRequest;
            // No eviction: even a newly signed variant cannot reuse a recorded request ID.
            if (_recorded.Count >= _capacity)
                return Outcome.CapacityReached;
            _recorded.Add(statement.RequestId);
            return Outcome.Recorded;
        }
    }
}
