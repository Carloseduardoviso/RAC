using RAC.Application;
using static RAC.Application.RacSystemScheduleReview;

namespace RAC.Tests;

public sealed class RacSystemScheduleReviewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);
    private static readonly string Proof = new('a', 64);
    private static RacOperationalWorkPlanner.Limits Limits => new(2, 1, 1, 2, TimeSpan.FromSeconds(5));
    private static RacOperationalResourcePolicy.Limits ResourceLimits => new(TimeSpan.FromMinutes(5), 80, 85, 90, 75, 80, 20, false);
    private static RacOrganizationCapacityPolicy.Limits CapacityLimits => new(100, 5, TimeSpan.FromHours(1), 2);
    private static RacOrganizationCapacityPolicy.Snapshot Capacity => new(60, 20, 2, 1, 4, 2, Now.AddHours(-2));

    private static RacAgentTask Scheduled(string specialist, int ageMinutes = 60) =>
        RacSpecialistSchedulePlan.ForWindow(
            Assert.Single(RacSpecialistSchedulePlan.Entries, x => x.Specialist == specialist), Now.AddMinutes(-ageMinutes));

    private static RacOperationalResourcePolicy.Snapshot[] Samples(int queued) =>
        [new("fixture-host", Now.AddSeconds(-20), 40, 50, 60, null, null, queued, 2, 1),
         new("fixture-host", Now.AddSeconds(-10), 40, 50, 60, null, null, queued, 2, 1)];

    private static RacMarketClock Calendar(string market, string state = "open", string version = "v1", string? hash = null)
    {
        var date = state == "unknown" ? Today.AddDays(-1) : Today;
        var hour = state == "unknown" ? Now.AddDays(-1) : Now;
        var kind = state == "closed" ? RacMarketDayKind.Closed : RacMarketDayKind.Normal;
        RacMarketSessionWindow[] windows = state == "closed" ? [] : [new(hour.AddHours(-1), hour.AddHours(1))];
        RacMarketSessionWindow[] interruptions = state == "interrupted" ? [new(hour.AddMinutes(-5), hour.AddMinutes(5))] : [];
        return RacMarketClock.Create(market, version, "UTC", "fixture-calendar", hash ?? Proof, date, date,
            [new(date, kind, windows, interruptions)]);
    }

    private static CalendarDeclaration Declared(RacMarketClock clock) => new(clock, Now.AddDays(-1));
    private static TaskMarketBinding Binding(RacAgentTask task, RacMarketClock clock) =>
        new(task.Id, clock.MarketId, clock.Version, clock.SourceSha256, Now.AddMinutes(-5));

    private static Review Run(IReadOnlyList<RacAgentTask> tasks, IReadOnlyList<TaskMarketBinding> bindings,
        IReadOnlyList<CalendarDeclaration> calendars, RacOperationalResourcePolicy.Snapshot[]? samples = null,
        RacOperationalWorkPlanner.Limits? limits = null, long budget = 100) =>
        Evaluate(limits ?? Limits, ResourceLimits,
            samples ?? Samples(tasks.Distinct().Count(x => x.Status is RacTaskStatus.Pending or RacTaskStatus.Running)),
            CapacityLimits, Capacity, Now, budget, tasks, bindings, calendars);

    [Fact]
    public void ClosedOlderOptionalDoesNotConsumeOpenEligibleTasksSlotOrAlterQueueSnapshot()
    {
        var daniel = Scheduled("daniel", 120);
        var gabriel = Scheduled("gabriel");
        var closed = Calendar("fixture-closed", "closed");
        var open = Calendar("fixture-open");
        RacAgentTask[] tasks = [gabriel, daniel];
        var prior = tasks.ToArray();

        // Original planner remains unchanged: it prioritizes by age independent of calendars.
        var baseline = RacOperationalWorkPlanner.Evaluate(Limits, ResourceLimits, Samples(2),
            CapacityLimits, Capacity, Now, 100, tasks);
        Assert.Equal(daniel.Id, Assert.Single(baseline.Decisions, x => x.Disposition == "OPTIONAL_CANDIDATE").TaskId);

        var review = Run(tasks, [Binding(daniel, closed), Binding(gabriel, open)], [Declared(closed), Declared(open)]);
        Assert.Equal(1, review.WorkPlan.AvailableOptionalSlots);
        Assert.DoesNotContain("QUEUE_SNAPSHOT_MISMATCH", review.WorkPlan.Reasons);
        var blocked = Assert.Single(review.WorkPlan.Decisions, x => x.TaskId == daniel.Id);
        Assert.Equal("DEFER_OPTIONAL", blocked.Disposition);
        Assert.Equal("MARKET_CLOSED", blocked.Reason);
        Assert.Equal(gabriel.Id, Assert.Single(review.WorkPlan.Decisions, x => x.Disposition == "OPTIONAL_CANDIDATE").TaskId);
        var allowed = Assert.Single(review.MarketReviews, x => x.TaskId == gabriel.Id);
        Assert.Equal("MARKET_SESSION_DECLARED", allowed.Reason);
        Assert.Equal(RacMarketClockState.ScheduledSession, allowed.Observation!.State);
        Assert.Equal(open.SourceSha256, allowed.Observation.SourceSha256);
        Assert.Equal(prior, tasks);
        Assert.False(review.TradingAuthorized);
        Assert.False(review.ExecutionAuthorized);
        Assert.False(review.SuspensionAuthorized);
        Assert.False(review.WorkPlan.ExecutionAuthorized);
    }

    [Theory]
    [InlineData("closed", "MARKET_CLOSED")]
    [InlineData("interrupted", "MARKET_INTERRUPTED")]
    [InlineData("unknown", "MARKET_CALENDAR_UNKNOWN")]
    public void NonSessionStatesNeverBecomeOptionalCandidates(string state, string reason)
    {
        var task = Scheduled("daniel");
        var clock = Calendar("fixture-market", state);
        var review = Run([task], [Binding(task, clock)], [Declared(clock)]);
        Assert.Equal(reason, Assert.Single(review.MarketReviews).Reason);
        Assert.Equal(reason, Assert.Single(review.WorkPlan.Decisions).Reason);
        Assert.Equal("DEFER_OPTIONAL", Assert.Single(review.WorkPlan.Decisions).Disposition);
    }

    [Fact]
    public void MissingFutureOrMismatchedCalendarEvidenceFailsClosed()
    {
        var task = Scheduled("daniel");
        var clock = Calendar("fixture-market");
        var binding = Binding(task, clock);
        var noBinding = Run([task], [], [Declared(clock)]);
        var futureBinding = Run([task], [binding with { AvailableUtc = Now.AddSeconds(1) }], [Declared(clock)]);
        Assert.Equal("MARKET_BINDING_MISSING", Assert.Single(noBinding.MarketReviews).Reason);
        Assert.Equal("MARKET_BINDING_MISSING", Assert.Single(futureBinding.MarketReviews).Reason);

        foreach (var evidence in new[]
        {
            Run([task], [binding], []),
            Run([task], [binding], [Declared(clock) with { AvailableUtc = Now.AddSeconds(1) }]),
            Run([task], [binding with { CalendarVersion = "v2" }], [Declared(clock)]),
            Run([task], [binding with { CalendarSourceSha256 = new string('b', 64) }], [Declared(clock)])
        })
        {
            var decision = Assert.Single(evidence.MarketReviews);
            Assert.Equal("MARKET_CALENDAR_UNAVAILABLE", decision.Reason);
            Assert.Null(decision.Observation);
            Assert.Equal("DEFER_OPTIONAL", Assert.Single(evidence.WorkPlan.Decisions).Disposition);
        }
    }

    [Fact]
    public void AmbiguousBindingAndSameIdentityCompetingCalendarsDoNotChooseAnOpenCalendar()
    {
        var task = Scheduled("daniel");
        var clock = Calendar("fixture-market");
        var alternative = Calendar("fixture-other", "closed");
        var binding = Binding(task, clock);
        var conflict = Run([task], [binding, Binding(task, alternative)], [Declared(clock), Declared(alternative)]);
        Assert.Equal("MARKET_BINDING_AMBIGUOUS", Assert.Single(conflict.MarketReviews).Reason);
        Assert.Null(Assert.Single(conflict.MarketReviews).Observation);
        var conflictingCalendar = Calendar(clock.MarketId, "closed");
        var ambiguous = Run([task], [binding], [Declared(clock), Declared(conflictingCalendar)]);
        Assert.Equal("MARKET_CALENDAR_AMBIGUOUS", Assert.Single(ambiguous.MarketReviews).Reason);
        Assert.Equal("DEFER_OPTIONAL", Assert.Single(ambiguous.WorkPlan.Decisions).Disposition);
    }

    [Fact]
    public void ExistingCriticalUnknownRunningRecoveryAndAttemptLimitRemainProtected()
    {
        var risk = Scheduled("rafael");
        var running = Scheduled("daniel") with { Status = RacTaskStatus.Running, Attempts = 1,
            LeaseId = new Guid("00000000-0000-0000-0000-000000000001"), LeaseUntilUtc = Now.AddMinutes(1) };
        var expired = Scheduled("gabriel") with { Status = RacTaskStatus.Running, Attempts = 1,
            LeaseId = new Guid("00000000-0000-0000-0000-000000000002"), LeaseUntilUtc = Now.AddSeconds(-1) };
        var exhausted = Scheduled("daniel", 120) with { Attempts = RacTaskLifecycle.MaxAttempts };
        var unknown = Scheduled("gabriel", 120) with { Description = "UNKNOWN_ROUTE" };
        var terminal = Scheduled("daniel", 180) with { Status = RacTaskStatus.Completed, Attempts = 1 };
        var clock = Calendar("fixture-closed", "closed");
        RacAgentTask[] tasks = [risk, running, expired, exhausted, unknown, terminal];
        var review = Run(tasks, tasks.Select(x => Binding(x, clock)).ToArray(), [Declared(clock)],
            limits: Limits with { MaxConcurrentTasks = 6 });
        Assert.Empty(review.MarketReviews);
        Assert.Equal("PROTECT_CRITICAL_PENDING", Assert.Single(review.WorkPlan.Decisions, x => x.TaskId == risk.Id).Disposition);
        Assert.Equal("PRESERVE_RUNNING", Assert.Single(review.WorkPlan.Decisions, x => x.TaskId == running.Id).Disposition);
        Assert.Equal("RECOVERY_REVIEW", Assert.Single(review.WorkPlan.Decisions, x => x.TaskId == expired.Id).Disposition);
        Assert.Equal("TASK_REVIEW_REQUIRED", Assert.Single(review.WorkPlan.Decisions, x => x.TaskId == exhausted.Id).Disposition);
        Assert.Equal("PROTECT_UNKNOWN_PENDING", Assert.Single(review.WorkPlan.Decisions, x => x.TaskId == unknown.Id).Disposition);
        Assert.Equal("IGNORE_TERMINAL", Assert.Single(review.WorkPlan.Decisions, x => x.TaskId == terminal.Id).Disposition);
        Assert.Equal(RacTaskStatus.Running, running.Status);
        Assert.Equal(1, expired.Attempts);
        Assert.False(review.SuspensionAuthorized);
    }

    [Fact]
    public void OpenSessionNeverOverridesResourcePressureQueueMismatchOrBudget()
    {
        var task = Scheduled("daniel");
        var clock = Calendar("fixture-market");
        var binding = Binding(task, clock);
        var pressured = Samples(1);
        pressured[1] = pressured[1] with { CpuPercent = 90 };
        foreach (var review in new[]
        {
            Run([task], [binding], [Declared(clock)], pressured),
            Run([task], [binding], [Declared(clock)], Samples(2)),
            Run([task], [binding], [Declared(clock)], budget: 101),
            Run([task], [binding], [Declared(clock)], [Samples(1)[1]])
        })
        {
            Assert.Equal("MARKET_SESSION_DECLARED", Assert.Single(review.MarketReviews).Reason);
            Assert.Equal(0, review.WorkPlan.AvailableOptionalSlots);
            Assert.Equal("DEFER_OPTIONAL", Assert.Single(review.WorkPlan.Decisions).Disposition);
            Assert.False(review.ExecutionAuthorized);
        }
    }

    [Fact]
    public void CriticalReservationsAndOneSpecialistLimitSurviveComposition()
    {
        var first = Scheduled("daniel", 120);
        var second = Scheduled("daniel");
        var other = Scheduled("gabriel");
        var critical = Scheduled("rafael");
        var open = Calendar("fixture-market");
        var review = Run([first, second, other, critical],
            [Binding(first, open), Binding(second, open), Binding(other, open)], [Declared(open)],
            limits: Limits with { MaxConcurrentTasks = 4, MaxOptionalBatch = 2 });
        Assert.Equal(new[] { first.Id, other.Id }.Order(), review.WorkPlan.Decisions
            .Where(x => x.Disposition == "OPTIONAL_CANDIDATE").Select(x => x.TaskId).Order());
        Assert.Equal("SPECIALIST_BUSY", Assert.Single(review.WorkPlan.Decisions, x => x.TaskId == second.Id).Reason);
        Assert.Equal("PROTECT_CRITICAL_PENDING", Assert.Single(review.WorkPlan.Decisions, x => x.TaskId == critical.Id).Disposition);
    }

    [Fact]
    public void FutureCompetingDeclarationCannotChangeKnownHistoricalDecision()
    {
        var task = Scheduled("daniel");
        var clock = Calendar("fixture-market");
        var competing = Calendar(clock.MarketId, "closed");
        var later = Calendar("fixture-other", "closed");
        var binding = Binding(task, clock) with { AvailableUtc = Now };
        var baseline = Run([task], [binding], [Declared(clock) with { AvailableUtc = Now }]);
        var augmented = Run([task], [binding, Binding(task, later) with { AvailableUtc = Now.AddSeconds(1) }],
            [Declared(clock) with { AvailableUtc = Now }, Declared(competing) with { AvailableUtc = Now.AddSeconds(1) }]);
        Assert.Equal(baseline.MarketReviews.ToArray(), augmented.MarketReviews.ToArray());
        Assert.Equal(baseline.WorkPlan.Decisions.ToArray(), augmented.WorkPlan.Decisions.ToArray());
        Assert.Equal("OPTIONAL_CANDIDATE", Assert.Single(augmented.WorkPlan.Decisions).Disposition);
    }
    [Fact]
    public void ExactDuplicateInputsAreIdempotentAndUnknownTaskBindingRejected()
    {
        var task = Scheduled("daniel");
        var open = Calendar("fixture-market");
        var binding = Binding(task, open);
        var calendar = Declared(open);
        var review = Run([task, task], [binding, binding], [calendar, calendar], Samples(1));
        Assert.Single(review.MarketReviews);
        Assert.Equal("OPTIONAL_CANDIDATE", Assert.Single(review.WorkPlan.Decisions).Disposition);
        Assert.Throws<ArgumentException>(() => Run([task], [binding with { TaskId = Guid.NewGuid() }], [calendar]));
        Assert.Throws<ArgumentException>(() => Run([task], [binding with { CalendarSourceSha256 = "bad-hash" }], [calendar]));
        Assert.Throws<ArgumentException>(() => Run([task, task with { Description = "conflict" }], [binding], [calendar], Samples(1)));
    }
}
