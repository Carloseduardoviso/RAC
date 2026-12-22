using RAC.Application;
using static RAC.Application.RacAgentEventOutbox;

namespace RAC.Tests;

public sealed class RacAgentEventOutboxTests
{
    private static readonly Guid Correlation = Guid.Parse("a2b82cc2-b7a0-4bd8-8bfb-6ac739c451c0");
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static RacVersionedAgentEvent.Envelope Event(long sequence = 1, string content = "Evidence") =>
        RacVersionedAgentEvent.Create("rebeca", "ana", RacMessageKind.Report, content, Correlation, sequence, Now);
    private static State Empty() => Create(Event());

    [Fact]
    public void EnqueueRequiresContinuousSequenceAndRejectsCollisionAcrossReplay()
    {
        var empty = Empty();
        Assert.Throws<InvalidOperationException>(() => Enqueue(empty, Event(2), Now));
        var first = Enqueue(empty, Event(), Now);
        Assert.Equal(1, first.Revision);
        Assert.Same(first, Enqueue(first, Event(), Now));
        Assert.Throws<InvalidOperationException>(() => Enqueue(first, Event(content: "tampered"), Now));
        Assert.Throws<ArgumentException>(() => Enqueue(first, Event() with { PayloadSha256 = "bad" }, Now));
        var wrongStream = RacVersionedAgentEvent.Create("carlos", "ana", RacMessageKind.Report,
            "Evidence", Correlation, 2, Now);
        Assert.Throws<InvalidOperationException>(() => Enqueue(first, wrongStream, Now));
        Assert.Throws<InvalidOperationException>(() => Enqueue(first, Event(3), Now));
    }

    [Fact]
    public void OnlyHeadCanBeClaimedAndReceiptMustMatchLeaseAndDigest()
    {
        var state = Enqueue(Enqueue(Empty(), Event(), Now), Event(2), Now);
        var claim = Claim(state, Now);
        Assert.Equal(DeliveryStatus.Leased, claim.Entries[0].Status);
        Assert.Equal(DeliveryStatus.Pending, claim.Entries[1].Status);
        Assert.False(claim.ExecutionAuthorized);
        Assert.False(claim.TradingAuthorized);
        Assert.Throws<InvalidOperationException>(() => Claim(claim, Now));
        var lease = claim.Entries[0].LeaseId!.Value;
        Assert.Throws<InvalidOperationException>(() => Acknowledge(claim, Event(2).Message.Id, lease, Event(2).PayloadSha256, Now));
        Assert.Throws<InvalidOperationException>(() => Acknowledge(claim, Event().Message.Id, Guid.NewGuid(), Event().PayloadSha256, Now));
        Assert.Throws<InvalidOperationException>(() => Acknowledge(claim, Event().Message.Id, lease, "bad", Now));
        var delivered = Acknowledge(claim, Event().Message.Id, lease, Event().PayloadSha256, Now);
        Assert.Equal(DeliveryStatus.Acknowledged, delivered.Entries[0].Status);
        Assert.Null(delivered.Entries[0].LeaseId);
        Assert.Equal(DeliveryStatus.Leased, Claim(delivered, Now).Entries[1].Status);
        Assert.Same(delivered, Enqueue(delivered, Event(), Now));
    }

    [Fact]
    public void ExpiredLeasesCannotAcknowledgeAndRetriesAreBoundedWithDeadLetterBlocking()
    {
        var state = Enqueue(Enqueue(Empty(), Event(), Now), Event(2), Now);
        var time = Now;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var claimed = Claim(state, time);
            var entry = claimed.Entries[0];
            Assert.Equal(attempt, entry.Attempts);
            Assert.Throws<InvalidOperationException>(() => RecoverExpired(claimed, time));
            time = entry.LeaseUntilUtc!.Value;
            Assert.Throws<InvalidOperationException>(() => Acknowledge(claimed, entry.Event.Message.Id,
                entry.LeaseId!.Value, entry.Event.PayloadSha256, time));
            state = RecoverExpired(claimed, time);
            Assert.Equal(attempt == MaxAttempts ? DeliveryStatus.DeadLetter : DeliveryStatus.Pending, state.Entries[0].Status);
            Assert.Throws<InvalidOperationException>(() => Claim(state, time));
            time = time.AddMinutes(5);
        }
        Assert.Throws<InvalidOperationException>(() => Claim(state, time));
        Assert.Equal(DeliveryStatus.Pending, state.Entries[1].Status);
        Assert.Null(state.Entries[0].LeaseId);
    }

    [Fact]
    public void FailureRequiresCurrentLeaseAndRejectsClockRegressionAndPrematureRetry()
    {
        var claim = Claim(Enqueue(Empty(), Event(), Now), Now);
        var lease = claim.Entries[0].LeaseId!.Value;
        Assert.Throws<InvalidOperationException>(() => Fail(claim, Event().Message.Id, Guid.NewGuid(), Now));
        Assert.Throws<InvalidOperationException>(() => Fail(claim, Event().Message.Id, lease, Now.AddSeconds(-1)));
        var pending = Fail(claim, Event().Message.Id, lease, Now);
        Assert.Throws<InvalidOperationException>(() => Claim(pending, Now));
        var retry = Claim(pending, Now.AddMinutes(5));
        Assert.NotEqual(lease, retry.Entries[0].LeaseId);
        Assert.Throws<InvalidOperationException>(() => Acknowledge(retry, Event().Message.Id, lease, Event().PayloadSha256, Now.AddMinutes(5)));
    }

    [Fact]
    public async Task StoreContractRejectsConcurrentClaimWithSameExpectedRevision()
    {
        var state = Enqueue(Empty(), Event(), Now);
        var store = new MemoryStore(state);
        var competingA = Claim(state, Now);
        var competingB = Claim(state, Now);
        var attempts = await Task.WhenAll(Task.Run(() => store.TryCommit(state.Revision, competingA)),
            Task.Run(() => store.TryCommit(state.Revision, competingB)));
        Assert.Single(attempts, x => x);
        var current = store.Read(state.Key);
        Assert.Equal(state.Revision + 1, current.Revision);
        Assert.Throws<InvalidOperationException>(() => Claim(current, Now));
    }

    [Fact]
    public void SnapshotRoundTripPreservesLeaseAndDetectsTruncationAndInvalidStates()
    {
        var state = Enqueue(Enqueue(Empty(), Event(), Now), Event(2), Now);
        var claim = Claim(state, Now);
        var json = System.Text.Json.JsonSerializer.Serialize(Capture(claim));
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<Snapshot>(json)!;
        var restored = Restore(claim.Key, claim.Revision, snapshot);
        Assert.Equal(claim.Revision, restored.Revision);
        Assert.Equal(claim.Entries[0], restored.Entries[0]);
        Assert.Throws<InvalidOperationException>(() => Claim(restored, Now));
        Assert.Throws<InvalidOperationException>(() => Restore(claim.Key, claim.Revision, snapshot with
        {
            Entries = [snapshot.Entries[0]]
        }));
        Assert.Throws<InvalidOperationException>(() => Restore(claim.Key, claim.Revision, snapshot with
        {
            Revision = claim.Revision - 1
        }));
        Assert.Throws<InvalidOperationException>(() => Restore(claim.Key, claim.Revision, snapshot with
        {
            Entries = [snapshot.Entries[0] with { LeaseId = null }, snapshot.Entries[1]]
        }));
        Assert.Throws<InvalidOperationException>(() => Restore(claim.Key, claim.Revision, snapshot with
        {
            Entries = [snapshot.Entries[0], snapshot.Entries[1] with { Status = DeliveryStatus.Acknowledged, Attempts = 1 }]
        }));
        Assert.Throws<ArgumentException>(() => Restore(claim.Key, claim.Revision, snapshot with
        {
            Entries = [snapshot.Entries[0] with { Event = Event() with { PayloadSha256 = "bad" } }, snapshot.Entries[1]]
        }));
        var expired = restored.Entries[0].LeaseUntilUtc!.Value;
        var recovered = RecoverExpired(restored, expired);
        var retry = Claim(recovered, expired.AddMinutes(5));
        Assert.NotEqual(claim.Entries[0].LeaseId, retry.Entries[0].LeaseId);
        Assert.False(retry.ExecutionAuthorized);
    }
    // Test reference only: no durable persistence or execution.
    private sealed class MemoryStore(State initial) : IRacAgentEventOutboxStore
    {
        private State _state = initial;
        private readonly object _gate = new();
        public State Read(StreamKey key) { lock (_gate) { Assert.Equal(_state.Key, key); return _state; } }
        public bool TryCommit(long expectedRevision, State next)
        {
            lock (_gate)
            {
                if (_state.Revision != expectedRevision || next.Revision != expectedRevision + 1 ||
                    _state.Key != next.Key) return false;
                _state = next;
                return true;
            }
        }
    }
}
