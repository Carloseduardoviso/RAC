namespace RAC.Application;

/// <summary>Read-only composition of specialist routes, explicit calendar declarations and the
/// existing operational work planner. Market evidence can only remove optional candidates;
/// it cannot authorize dispatch, market activity, risk, budget, worker suspension or leases.
/// </summary>
public static class RacSystemScheduleReview
{
    public sealed record TaskMarketBinding(Guid TaskId, string MarketId, string CalendarVersion,
        string CalendarSourceSha256, DateTimeOffset AvailableUtc);
    public sealed record CalendarDeclaration(RacMarketClock Clock, DateTimeOffset AvailableUtc);

    public sealed record MarketReview(Guid TaskId, string Reason, RacMarketClockObservation? Observation)
    {
        public bool DeclaredSession => Observation?.State == RacMarketClockState.ScheduledSession;
        public bool TradingAuthorized => false;
    }

    public sealed record Review(RacOperationalWorkPlanner.Plan WorkPlan, IReadOnlyList<MarketReview> MarketReviews)
    {
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
        public bool SuspensionAuthorized => false;
    }

    public static Review Evaluate(RacOperationalWorkPlanner.Limits limits,
        RacOperationalResourcePolicy.Limits resourceLimits,
        IReadOnlyList<RacOperationalResourcePolicy.Snapshot> samples,
        RacOrganizationCapacityPolicy.Limits capacityLimits, RacOrganizationCapacityPolicy.Snapshot capacity,
        DateTimeOffset now, long requestedBudget, IReadOnlyList<RacAgentTask> tasks,
        IReadOnlyList<TaskMarketBinding> bindings, IReadOnlyList<CalendarDeclaration> calendars)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(calendars);
        now = now.ToUniversalTime();
        if (now == default || tasks.Count > 10000 || bindings.Count > 10000 || calendars.Count > 1000 ||
            tasks.Any(x => x is null) || bindings.Any(x => x is null) || calendars.Any(x => x is null))
            throw new ArgumentException("Invalid integrated schedule dimensions.");

        var taskIds = tasks.Select(x => x.Id).ToHashSet();
        if (bindings.Any(x => x.TaskId == Guid.Empty || !taskIds.Contains(x.TaskId) || x.AvailableUtc == default) ||
            calendars.Any(x => x.AvailableUtc == default || x.Clock is null))
            throw new ArgumentException("Invalid declared market evidence scope.");

        // Ignore future declarations before selecting or comparing known calendar metadata.
        var availableBindings = bindings.Where(x => x.AvailableUtc <= now)
            .Select(x => x with { AvailableUtc = x.AvailableUtc.ToUniversalTime() }).Distinct().ToArray();
        if (availableBindings.Any(x => !ValidLabel(x.MarketId, 64) || !ValidLabel(x.CalendarVersion, 128) ||
            x.CalendarSourceSha256 is not { Length: 64 } ||
            x.CalendarSourceSha256.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f'))))
            throw new ArgumentException("Invalid known calendar binding.");

        var availableCalendars = calendars.Where(x => x.AvailableUtc <= now)
            .Select(x => x with { AvailableUtc = x.AvailableUtc.ToUniversalTime() }).Distinct()
            .ToLookup(x => (x.Clock.MarketId, x.Clock.Version, x.Clock.SourceSha256));
        // Same identity with distinct calendar instances is ambiguous: the declared source
        // digest does not authenticate their payloads. Never choose the convenient calendar.
        var bindingsByTask = availableBindings.ToLookup(x => x.TaskId);
        var reviews = new List<MarketReview>();
        var denials = new Dictionary<Guid, string>();

        foreach (var task in tasks.GroupBy(x => x.Id).Select(x => x.First())
                     .Where(x => x.Status == RacTaskStatus.Pending && x.Attempts < RacTaskLifecycle.MaxAttempts &&
                         RacOperationalWorkPlanner.IsKnownOptionalRoute(x))
                     .OrderBy(x => x.Id))
        {
            MarketReview review;
            var taskBindings = bindingsByTask[task.Id].ToArray();
            if (taskBindings.Length == 0)
                review = new(task.Id, "MARKET_BINDING_MISSING", null);
            else if (taskBindings.Length != 1)
                review = new(task.Id, "MARKET_BINDING_AMBIGUOUS", null);
            else
            {
                var binding = taskBindings[0];
                var matches = availableCalendars[(binding.MarketId, binding.CalendarVersion, binding.CalendarSourceSha256)].ToArray();
                if (matches.Length == 0)
                    review = new(task.Id, "MARKET_CALENDAR_UNAVAILABLE", null);
                else if (matches.Length != 1)
                    review = new(task.Id, "MARKET_CALENDAR_AMBIGUOUS", null);
                else
                {
                    var observation = matches[0].Clock.At(now);
                    var reason = observation.State switch
                    {
                        RacMarketClockState.ScheduledSession => "MARKET_SESSION_DECLARED",
                        RacMarketClockState.Closed => "MARKET_CLOSED",
                        RacMarketClockState.Interrupted => "MARKET_INTERRUPTED",
                        _ => "MARKET_CALENDAR_UNKNOWN"
                    };
                    review = new(task.Id, reason, observation);
                }
            }
            reviews.Add(review);
            if (!review.DeclaredSession)
                denials.Add(task.Id, review.Reason);
        }

        // No task removed, no route rewritten and no fabricated queue count:
        // the existing planner alone decides resource/capacity/priority/critical reservations.
        var plan = RacOperationalWorkPlanner.EvaluateWithOptionalDenials(limits, resourceLimits,
            samples, capacityLimits, capacity, now, requestedBudget, tasks, denials);
        return new(plan, Array.AsReadOnly(reviews.ToArray()));
    }

    private static bool ValidLabel(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum &&
        value == value.Trim() && !value.Any(char.IsControl);
}
