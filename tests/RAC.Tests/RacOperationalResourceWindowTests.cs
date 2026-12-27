using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacOperationalResourceWindowTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Hash = new('A', 64);
    private static readonly string OtherHash = new('B', 64);
    private static RacOperationalWorkPlanner.Limits WorkLimits() => new(4, 1, 2, 2, TimeSpan.FromMilliseconds(100));
    private static RacOperationalResourcePolicy.Limits ResourceLimits() =>
        new(TimeSpan.FromMinutes(5), 80, 85, 90, 75, 80, 20, false);
    private static RacOrganizationCapacityPolicy.Limits CapacityLimits() => new(100, 5, TimeSpan.FromHours(1), 2);
    private static RacOrganizationCapacityPolicy.Snapshot Capacity() => new(60, 20, 2, 1, 4, 2, Now.AddHours(-2));
    private static RacAgentTask Optional() => new(Guid.NewGuid(), "rebeca", "gabriel", "QUANTITATIVE_RESEARCH",
        RacTaskStatus.Pending, 0, Now.AddMinutes(-10), null, null);
    private static RacAgentTask Critical() => new(Guid.NewGuid(), "carlos", "rafael", "CAPITAL_ANALYSIS",
        RacTaskStatus.Pending, 0, Now.AddMinutes(-10), null, null);
    private static RacAgentTask Running() => new(Guid.NewGuid(), "rebeca", "daniel", "MARKET_DISCOVERY",
        RacTaskStatus.Running, 1, Now.AddMinutes(-10), Guid.NewGuid(), Now.AddMinutes(5));

    private sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = Now;
        public override DateTimeOffset GetUtcNow() => Utc;
    }

    private sealed class HostSource(MutableClock clock, Func<int, RacResourceHostReading> reads) : IRacHostResourceSource
    {
        public int Count { get; private set; }
        public Task<RacResourceHostReading> ReadAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var index = Count++;
            clock.Utc = Now.AddSeconds(index);
            return Task.FromResult(reads(index));
        }
    }

    private sealed class QueueSource(Func<int, RacResourceQueueReading> reads) : IRacQueueResourceSource
    {
        public int Count { get; private set; }
        public Task<RacResourceQueueReading> ReadAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(reads(Count++));
        }
    }

    private static RacResourceHostReading HealthyHost(int i) =>
        new("fixture-host", Now.AddSeconds(i).AddMilliseconds(-20), 40, 50, 60);
    private static RacResourceQueueReading StableQueue(int i, int tasks) =>
        new(Now.AddSeconds(i).AddMilliseconds(-10), tasks, 2, 1, Hash);

    private static (RacOperationalResourceReader Reader, HostSource Host, QueueSource Queue) Setup(
        int count, Func<int, RacResourceHostReading>? host = null, Func<int, RacResourceQueueReading>? queue = null)
    {
        var clock = new MutableClock();
        var h = new HostSource(clock, host ?? HealthyHost);
        var q = new QueueSource(queue ?? (i => StableQueue(i, count)));
        return (new RacOperationalResourceReader(h, q, clock), h, q);
    }

    private static Task<RacOperationalResourceReader.WorkReview> Review(
        RacOperationalResourceReader reader, IReadOnlyList<RacAgentTask> tasks,
        RacOperationalWorkPlanner.Limits? limits = null,
        RacOperationalResourcePolicy.Limits? resources = null, long budget = 100,
        CancellationToken cancellation = default) =>
        reader.ReviewWorkAsync(limits ?? WorkLimits(), resources ?? ResourceLimits(), CapacityLimits(), Capacity(),
            budget, tasks, cancellation);

    [Fact]
    public async Task ReadsExactlyTwoConsecutiveObservationsAndReusesPlannerWithStableQueueEvidence()
    {
        var tasks = new[] { Optional(), Critical() };
        var source = Setup(tasks.Length);
        var review = await Review(source.Reader, tasks);
        Assert.Equal(2, source.Host.Count);
        Assert.Equal(2, source.Queue.Count);
        Assert.Equal(2, review.Observations.Count);
        Assert.Equal(new[] { Hash, Hash }, review.Observations.Select(x => x.QueueEvidenceSha256));
        Assert.Empty(review.EvidenceWarnings);
        Assert.Equal(2, review.WorkPlan.HeadroomSamplesAccepted);
        Assert.Equal("OPTIONAL_CANDIDATE", review.WorkPlan.Decisions.Single(x => x.TaskId == tasks[0].Id).Disposition);
        Assert.Equal("PROTECT_CRITICAL_PENDING", review.WorkPlan.Decisions.Single(x => x.TaskId == tasks[1].Id).Disposition);
        Assert.False(review.ExecutionAuthorized);
        Assert.False(review.TradingAuthorized);
        Assert.False(review.SuspensionAuthorized);
        Assert.All(review.Observations, x => { Assert.Null(x.Snapshot.GpuPercent); Assert.Null(x.Snapshot.VramPercent); });
    }

    [Fact]
    public async Task ChangedDigestWithUnchangedCountsFailsClosedAndPreservesRunningAndCriticalTasks()
    {
        var tasks = new[] { Optional(), Critical(), Running() };
        var source = Setup(tasks.Length, queue: i => StableQueue(i, tasks.Length) with
        { QueueEvidenceSha256 = i == 0 ? Hash : OtherHash });
        var result = await Review(source.Reader, tasks);
        Assert.Equal(2, result.Observations.Count);
        Assert.Contains("QUEUE_EVIDENCE_CHANGED", result.EvidenceWarnings);
        Assert.Equal(0, result.WorkPlan.AvailableOptionalSlots);
        Assert.Equal("DEFER_OPTIONAL", result.WorkPlan.Decisions.Single(x => x.TaskId == tasks[0].Id).Disposition);
        Assert.Equal("PROTECT_CRITICAL_PENDING", result.WorkPlan.Decisions.Single(x => x.TaskId == tasks[1].Id).Disposition);
        Assert.Equal("PRESERVE_RUNNING", result.WorkPlan.Decisions.Single(x => x.TaskId == tasks[2].Id).Disposition);
        Assert.False(result.SuspensionAuthorized);
    }

    [Fact]
    public async Task ContradictoryQueueCountsWithSameDigestCannotCreateSustainedHeadroom()
    {
        var task = Optional();
        var source = Setup(1, queue: i => StableQueue(i, i == 0 ? 2 : 1));
        var review = await Review(source.Reader, [task]);
        Assert.Contains("QUEUE_COUNTS_CHANGED", review.EvidenceWarnings);
        Assert.Equal(0, review.WorkPlan.AvailableOptionalSlots);
        Assert.Equal("DEFER_OPTIONAL", Assert.Single(review.WorkPlan.Decisions).Disposition);
    }

    [Fact]
    public async Task ChangedHostSourceCannotCreateSustainedHeadroom()
    {
        var source = Setup(1, host: i => HealthyHost(i) with { SourceId = i == 0 ? "first-host" : "other-host" });
        var review = await Review(source.Reader, [Optional()]);
        Assert.Contains("HOST_SOURCE_CHANGED", review.EvidenceWarnings);
        Assert.Equal(0, review.WorkPlan.AvailableOptionalSlots);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplayedComponentTimestampIsRejectedEvenWhenOtherComponentMoves(bool replayHost)
    {
        var source = Setup(1,
            host: i => HealthyHost(replayHost ? 0 : i),
            queue: i => StableQueue(replayHost ? i : 0, 1));
        var review = await Review(source.Reader, [Optional()]);
        Assert.Contains("OBSERVATION_NOT_MONOTONIC", review.EvidenceWarnings);
        Assert.Equal(0, review.WorkPlan.AvailableOptionalSlots);
    }

    [Fact]
    public async Task FutureComponentCannotBeHiddenByLaterHealthyObservation()
    {
        var source = Setup(1, queue: i => i == 0
            ? StableQueue(i, 1) with { ObservedUtc = Now.AddMilliseconds(10) }
            : StableQueue(i, 1));
        var review = await Review(source.Reader, [Optional()]);
        Assert.Contains("OBSERVATION_CLOCK_INCONSISTENT", review.EvidenceWarnings);
        Assert.Equal(0, review.WorkPlan.AvailableOptionalSlots);
        Assert.Equal(2, source.Queue.Count);
    }

    [Fact]
    public async Task RecentPressureAndBudgetDeniedRemainAuthoritativeWithoutRecollection()
    {
        var source = Setup(1, host: i => HealthyHost(i) with { CpuPercent = i == 0 ? 90 : 40 });
        var review = await Review(source.Reader, [Optional()], budget: 101);
        Assert.Equal(2, source.Host.Count);
        Assert.Equal(0, review.WorkPlan.AvailableOptionalSlots);
        Assert.Contains("HEADROOM_NOT_SUSTAINED", review.WorkPlan.Reasons);
        Assert.Contains("OWNER_BUDGET_APPROVAL_REQUIRED", review.WorkPlan.Reasons);
        Assert.Empty(review.EvidenceWarnings);
    }

    [Fact]
    public async Task InvalidLimitsAndCancellationAreRejectedBeforeSources()
    {
        var source = Setup(1);
        foreach (var limits in new[]
        {
            WorkLimits() with { RequiredHeadroomSamples = 1 },
            WorkLimits() with { RequiredHeadroomSamples = 13 },
            WorkLimits() with { MinimumSampleSpacing = TimeSpan.Zero },
            WorkLimits() with { MinimumSampleSpacing = TimeSpan.FromSeconds(6) }
        })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => Review(source.Reader, [Optional()], limits));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => Review(source.Reader, [Optional()],
            resources: ResourceLimits() with { MaxAge = TimeSpan.FromMilliseconds(10) }));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Review(source.Reader, [Optional()], cancellation: cts.Token));
        Assert.Equal(0, source.Host.Count);
        Assert.Equal(0, source.Queue.Count);
    }

    [Fact]
    public async Task CancellationWithinHostReadDoesNotStartQueueRead()
    {
        using var cts = new CancellationTokenSource();
        var source = Setup(1, host: i => { cts.Cancel(); return HealthyHost(i); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Review(source.Reader, [Optional()], cancellation: cts.Token));
        Assert.Equal(1, source.Host.Count);
        Assert.Equal(0, source.Queue.Count);
    }

    [Fact]
    public async Task CancellationWithinQueueReadDoesNotStartAnotherRead()
    {
        using var cts = new CancellationTokenSource();
        var source = Setup(1, queue: i => { cts.Cancel(); return StableQueue(i, 1); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Review(source.Reader, [Optional()], cancellation: cts.Token));
        Assert.Equal(1, source.Host.Count);
        Assert.Equal(1, source.Queue.Count);
    }

    [Fact]
    public async Task TaskListIsFrozenBeforeAsynchronousCollection()
    {
        var original = Optional();
        var tasks = new List<RacAgentTask> { original };
        var source = Setup(1, host: i => { if (i == 0) tasks.Add(Critical()); return HealthyHost(i); });
        var review = await Review(source.Reader, tasks);
        Assert.Equal(2, tasks.Count);
        Assert.Equal(original.Id, Assert.Single(review.WorkPlan.Decisions).TaskId);
        Assert.Equal("OPTIONAL_CANDIDATE", Assert.Single(review.WorkPlan.Decisions).Disposition);
    }

    [Fact]
    public async Task MalformedQueueEvidenceIsNotRetriedOrReplaced()
    {
        var source = Setup(1, queue: i => StableQueue(i, 1) with { QueueEvidenceSha256 = "bad" });
        await Assert.ThrowsAsync<ArgumentException>(() => Review(source.Reader, [Optional()]));
        Assert.Equal(1, source.Host.Count);
        Assert.Equal(1, source.Queue.Count);
    }
    [Fact]
    public async Task BothComponentsNeedFullSampleSpacingEvenIfCompositeTimestampMovesFarEnough()
    {
        var source = Setup(1, host: i => HealthyHost(i) with { ObservedUtc = Now.AddSeconds(i - 2) },
            queue: i => StableQueue(i, 1) with { ObservedUtc = Now.AddMilliseconds(-100 + 50 * i) });
        var result = await Review(source.Reader, [Optional()]);
        Assert.Contains("COMPONENT_SPACING_INSUFFICIENT", result.EvidenceWarnings);
        Assert.Equal(0, result.WorkPlan.AvailableOptionalSlots);
    }

    [Fact]
    public async Task CancellationWhileWaitingForSecondSampleStopsCollection()
    {
        using var cts = new CancellationTokenSource();
        var source = Setup(1, queue: i =>
        {
            cts.CancelAfter(TimeSpan.FromMilliseconds(20));
            return StableQueue(i, 1);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Review(source.Reader, [Optional()],
            WorkLimits() with { MinimumSampleSpacing = TimeSpan.FromSeconds(5) }, cancellation: cts.Token));
        Assert.Equal(1, source.Host.Count);
        Assert.Equal(1, source.Queue.Count);
    }

    [Fact]
    public async Task NullHostIsRejectedWithoutReadingQueue()
    {
        var source = Setup(1, host: _ => null!);
        await Assert.ThrowsAsync<ArgumentNullException>(() => Review(source.Reader, [Optional()]));
        Assert.Equal(1, source.Host.Count);
        Assert.Equal(0, source.Queue.Count);
    }

}
