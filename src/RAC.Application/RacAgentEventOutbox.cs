namespace RAC.Application;

/// <summary>Pure, advisory delivery-state contract. No transport or business effect is performed.</summary>
public static class RacAgentEventOutbox
{
    public const int MaxAttempts = 3;
    public const int MaxEntries = 1000;
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    public enum DeliveryStatus { Pending, Leased, Acknowledged, DeadLetter }
    public sealed record StreamKey(int SchemaVersion, string Sender, string Recipient, RacMessageKind Kind, Guid CorrelationId);
    public sealed record Entry(RacVersionedAgentEvent.Envelope Event, DeliveryStatus Status,
        int Attempts, Guid? LeaseId, DateTimeOffset? LeaseUntilUtc, DateTimeOffset? RetryAtUtc);

    /// <summary>Immutable stream proposal. The store must maintain revision and content atomically.</summary>
    public sealed class State
    {
        internal State(StreamKey key, long revision, DateTimeOffset changedUtc, IEnumerable<Entry> entries)
        {
            Key = key;
            Revision = revision;
            ChangedUtc = changedUtc;
            Entries = Array.AsReadOnly(entries.ToArray());
        }

        public StreamKey Key { get; }
        public long Revision { get; }
        public DateTimeOffset ChangedUtc { get; }
        public IReadOnlyList<Entry> Entries { get; }
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    // Nonempty persisted representation; absence of a row is not an empty checkpoint.
    public sealed record Snapshot(int Version, StreamKey Key, long Revision,
        DateTimeOffset ChangedUtc, Entry[] Entries);

    public static Snapshot Capture(State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Entries.Count == 0)
            throw new InvalidOperationException("An empty stream is not a persisted checkpoint.");
        return new(1, state.Key, state.Revision, state.ChangedUtc, state.Entries.ToArray());
    }

    /// <summary>
    /// Restore structurally consistent state against an independently read store key/revision.
    /// This does not authenticate persisted bytes or replace transactional store integrity.
    /// </summary>
    public static State Restore(StreamKey expectedKey, long expectedRevision, Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Version != 1 || expectedKey is null || snapshot.Key != expectedKey ||
            snapshot.Revision != expectedRevision || expectedRevision <= 0 ||
            snapshot.Entries is null || snapshot.Entries.Length is < 1 or > MaxEntries ||
            snapshot.ChangedUtc.Offset != TimeSpan.Zero ||
            snapshot.ChangedUtc > DateTimeOffset.MaxValue.Add(LeaseDuration.Negate()))
            throw new InvalidOperationException("Invalid outbox checkpoint boundary.");

        var entries = snapshot.Entries.ToArray();
        var encounteredHead = false;
        long computedRevision = entries.Length; // Each event was enqueued exactly once.
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (entry is null || KeyFor(entry.Event) != expectedKey ||
                entry.Event.Sequence != index + 1L || entry.Event.Message.CreatedUtc > snapshot.ChangedUtc ||
                entry.Attempts is < 0 or > MaxAttempts)
                throw new InvalidOperationException("Invalid checkpoint event or sequence.");

            if (encounteredHead && (entry.Status != DeliveryStatus.Pending || entry.Attempts != 0))
                throw new InvalidOperationException("Checkpoint overtook an unacknowledged event.");

            var unleased = entry.LeaseId is null && entry.LeaseUntilUtc is null;
            var valid = entry.Status switch
            {
                DeliveryStatus.Pending => unleased && entry.Attempts < MaxAttempts &&
                    (entry.Attempts == 0 ? entry.RetryAtUtc is null :
                        ValidDeadline(entry.RetryAtUtc, entry.Event.Message.CreatedUtc, snapshot.ChangedUtc, RetryDelay)),
                DeliveryStatus.Leased => entry.Attempts > 0 && entry.LeaseId is { } lease &&
                    lease != Guid.Empty && entry.RetryAtUtc is null &&
                    ValidDeadline(entry.LeaseUntilUtc, entry.Event.Message.CreatedUtc, snapshot.ChangedUtc, LeaseDuration),
                DeliveryStatus.Acknowledged => unleased && entry.Attempts > 0 && entry.RetryAtUtc is null,
                DeliveryStatus.DeadLetter => unleased && entry.Attempts == MaxAttempts && entry.RetryAtUtc is null,
                _ => false
            };
            if (!valid)
                throw new InvalidOperationException("Invalid checkpoint delivery state.");

            // Each attempt accounts for a claim and disposition, except the current lease.
            computedRevision += 2L * entry.Attempts - (entry.Status == DeliveryStatus.Leased ? 1 : 0);
            if (entry.Status != DeliveryStatus.Acknowledged)
                encounteredHead = true;
        }
        if (computedRevision != expectedRevision)
            throw new InvalidOperationException("Checkpoint revision does not account for its transitions.");
        return new(expectedKey, expectedRevision, snapshot.ChangedUtc, entries);
    }

    private static bool ValidDeadline(DateTimeOffset? deadline, DateTimeOffset eventUtc,
        DateTimeOffset changedUtc, TimeSpan duration) =>
        deadline is { } value && value.Offset == TimeSpan.Zero &&
        value >= eventUtc.Add(duration) && value <= changedUtc.Add(duration);
    private static StreamKey KeyFor(RacVersionedAgentEvent.Envelope envelope)
    {
        var message = RacVersionedAgentEvent.Validate(envelope);
        return new(envelope.SchemaVersion, message.Sender, message.Recipient, message.Kind, message.CorrelationId);
    }

    public static State Create(RacVersionedAgentEvent.Envelope streamIdentity)
    {
        var key = KeyFor(streamIdentity);
        return new(key, 0, streamIdentity.Message.CreatedUtc, []);
    }

    public static State Enqueue(State state, RacVersionedAgentEvent.Envelope envelope, DateTimeOffset now)
    {
        CheckTime(state, now);
        var key = KeyFor(envelope);
        if (key != state.Key || envelope.Message.CreatedUtc > now)
            throw new InvalidOperationException("Stream identity or event time mismatch.");

        if (envelope.Sequence <= state.Entries.Count)
        {
            var prior = state.Entries[(int)envelope.Sequence - 1].Event;
            if (prior != envelope)
                throw new InvalidOperationException("Conflicting event identity.");
            return state; // Retain original receipt and lease on idempotent producer retry.
        }
        if (state.Entries.Count >= MaxEntries || envelope.Sequence != (long)state.Entries.Count + 1)
            throw new InvalidOperationException("Outbox capacity or sequence boundary exceeded.");
        return new(state.Key, checked(state.Revision + 1), now, state.Entries.Append(
            new Entry(envelope, DeliveryStatus.Pending, 0, null, null, null)));
    }

    public static State Claim(State state, DateTimeOffset now)
    {
        CheckTime(state, now);
        var index = Head(state);
        var entry = state.Entries[index];
        if (entry.Status != DeliveryStatus.Pending || entry.Attempts >= MaxAttempts ||
            entry.RetryAtUtc is { } retryAt && now < retryAt)
            throw new InvalidOperationException("Head is not claimable.");

        return Replace(state, index, entry with
        {
            Status = DeliveryStatus.Leased, Attempts = entry.Attempts + 1,
            LeaseId = Guid.NewGuid(), LeaseUntilUtc = now.Add(LeaseDuration), RetryAtUtc = null
        }, now);
    }

    public static State Acknowledge(State state, Guid eventId, Guid leaseId, string payloadSha256, DateTimeOffset now)
    {
        var index = RequireCurrentLease(state, eventId, leaseId, now);
        var entry = state.Entries[index];
        if (!string.Equals(entry.Event.PayloadSha256, payloadSha256, StringComparison.Ordinal))
            throw new InvalidOperationException("Receipt digest mismatch.");
        return Replace(state, index, entry with
        {
            Status = DeliveryStatus.Acknowledged, LeaseId = null, LeaseUntilUtc = null, RetryAtUtc = null
        }, now);
    }

    public static State Fail(State state, Guid eventId, Guid leaseId, DateTimeOffset now)
    {
        var index = RequireCurrentLease(state, eventId, leaseId, now);
        return RetryOrDeadLetter(state, index, now);
    }

    public static State RecoverExpired(State state, DateTimeOffset now)
    {
        CheckTime(state, now);
        var index = Head(state);
        var entry = state.Entries[index];
        if (entry.Status != DeliveryStatus.Leased || entry.LeaseUntilUtc is not { } expiry || now < expiry)
            throw new InvalidOperationException("Head has no expired lease.");
        return RetryOrDeadLetter(state, index, now);
    }

    private static State RetryOrDeadLetter(State state, int index, DateTimeOffset now)
    {
        var entry = state.Entries[index];
        var exhausted = entry.Attempts >= MaxAttempts;
        return Replace(state, index, entry with
        {
            Status = exhausted ? DeliveryStatus.DeadLetter : DeliveryStatus.Pending,
            LeaseId = null, LeaseUntilUtc = null, RetryAtUtc = exhausted ? null : now.Add(RetryDelay)
        }, now);
    }

    private static void CheckTime(State state, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (now.Offset != TimeSpan.Zero || now < state.ChangedUtc || now > DateTimeOffset.MaxValue.Add(LeaseDuration.Negate()))
            throw new InvalidOperationException("Noncanonical or regressing outbox clock.");
    }

    private static int Head(State state)
    {
        for (var i = 0; i < state.Entries.Count; i++)
            if (state.Entries[i].Status != DeliveryStatus.Acknowledged)
                return i; // Dead letter intentionally blocks later sequence entries.
        throw new InvalidOperationException("Stream has no unacknowledged event.");
    }

    private static int RequireCurrentLease(State state, Guid eventId, Guid leaseId, DateTimeOffset now)
    {
        CheckTime(state, now);
        var index = Head(state);
        var entry = state.Entries[index];
        if (entry.Status != DeliveryStatus.Leased || entry.Event.Message.Id != eventId ||
            leaseId == Guid.Empty || entry.LeaseId != leaseId || entry.LeaseUntilUtc is not { } expiry || now >= expiry)
            throw new InvalidOperationException("Event or lease is invalid or expired.");
        return index;
    }

    private static State Replace(State state, int index, Entry replacement, DateTimeOffset now)
    {
        var next = state.Entries.ToArray();
        next[index] = replacement;
        return new(state.Key, checked(state.Revision + 1), now, next);
    }
}

/// <summary>
/// Persistence boundary only. A durable implementation must atomically insert/read/update by stream
/// and expected revision, reject stale writers and link producer state in the same transaction.
/// An in-memory or successful CAS result is not proof of delivery, authentication or execution.
/// </summary>
public interface IRacAgentEventOutboxStore
{
    RacAgentEventOutbox.State Read(RacAgentEventOutbox.StreamKey key);
    bool TryCommit(long expectedRevision, RacAgentEventOutbox.State next);
}
