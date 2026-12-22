namespace RAC.Application;

/// <summary>
/// Isolated advisory proposal only. Reuses resource/capacity and task schedule
/// contracts, without dispatching, acquiring leases, suspending workers or
/// changing budgets, risk, or permissions.
/// </summary>
public static class RacOperationalWorkPlanner
{
    public sealed record Limits(int MaxConcurrentTasks,int ReservedCriticalSlots,int MaxOptionalBatch,
        int RequiredHeadroomSamples,TimeSpan MinimumSampleSpacing);
    public sealed record Decision(Guid TaskId,string Specialist,string Disposition,string Reason);
    public sealed record Plan(RacOperationalResourcePolicy.Assessment ResourceAssessment,int HeadroomSamplesAccepted,
        int AvailableOptionalSlots,IReadOnlyList<Decision> Decisions,IReadOnlyList<string> Reasons)
    {
        public bool TradingAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool SuspensionAuthorized=>false;
    }

    private enum WorkKind { KnownOptional,KnownCritical,UnknownProtected }

    public static Plan Evaluate(Limits limits,RacOperationalResourcePolicy.Limits resourceLimits,
        IReadOnlyList<RacOperationalResourcePolicy.Snapshot> samples,
        RacOrganizationCapacityPolicy.Limits capacityLimits,RacOrganizationCapacityPolicy.Snapshot capacity,
        DateTimeOffset now,long requestedBudget,IReadOnlyList<RacAgentTask> tasks)
        => EvaluateWithOptionalDenials(limits,resourceLimits,samples,capacityLimits,capacity,now,requestedBudget,
            tasks,new Dictionary<Guid,string>());

    // A compositional gate may only deny explicitly classified pending optional routes.
    // Public evaluation has no additional denials; all existing guards remain authoritative.
    internal static Plan EvaluateWithOptionalDenials(Limits limits,RacOperationalResourcePolicy.Limits resourceLimits,
        IReadOnlyList<RacOperationalResourcePolicy.Snapshot> samples,
        RacOrganizationCapacityPolicy.Limits capacityLimits,RacOrganizationCapacityPolicy.Snapshot capacity,
        DateTimeOffset now,long requestedBudget,IReadOnlyList<RacAgentTask> tasks,
        IReadOnlyDictionary<Guid,string> optionalDenials)
    {
        ArgumentNullException.ThrowIfNull(optionalDenials);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(resourceLimits);
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(tasks);
        if(limits.MaxConcurrentTasks is <1 or >1000 || limits.ReservedCriticalSlots<1 ||
            limits.ReservedCriticalSlots>limits.MaxConcurrentTasks || limits.MaxOptionalBatch<0 ||
            limits.MaxOptionalBatch>limits.MaxConcurrentTasks || limits.RequiredHeadroomSamples is <2 or >12 ||
            limits.MinimumSampleSpacing<=TimeSpan.Zero || resourceLimits.MaxAge<=TimeSpan.Zero ||
            limits.MinimumSampleSpacing.Ticks>resourceLimits.MaxAge.Ticks/(limits.RequiredHeadroomSamples-1) ||
            samples.Count is <1 or >120 || tasks.Count>10000 || samples.Any(x=>x is null) || tasks.Any(x=>x is null))
            throw new ArgumentException("Invalid resource planning dimensions.");

        var history=samples.Select(x=>x with {ObservedUtc=x.ObservedUtc.ToUniversalTime()})
            .Distinct().OrderByDescending(x=>x.ObservedUtc).ToArray();
        if(history.GroupBy(x=>x.ObservedUtc).Any(g=>g.Count()!=1))
            throw new ArgumentException("Conflicting resource observation timestamp.");

        foreach(var task in tasks)ValidateTask(task,now);
        var canonical=tasks.Select(x=>x with {UpdatedUtc=x.UpdatedUtc.ToUniversalTime(),
            LeaseUntilUtc=x.LeaseUntilUtc?.ToUniversalTime()}).Distinct()
            .OrderBy(x=>x.UpdatedUtc).ThenBy(x=>x.Id).ToArray();
        if(canonical.GroupBy(x=>x.Id).Any(g=>g.Count()!=1))
            throw new ArgumentException("Conflicting task identity.");
        if(optionalDenials.Count>0)
        {
            var tasksById=canonical.ToDictionary(x=>x.Id);
            if(optionalDenials.Count>tasksById.Count||optionalDenials.Any(x=>
                !tasksById.TryGetValue(x.Key,out var task)||task.Status!=RacTaskStatus.Pending||
                task.Attempts>=RacTaskLifecycle.MaxAttempts||!IsKnownOptionalRoute(task)||
                string.IsNullOrWhiteSpace(x.Value)||x.Value.Length>80||x.Value.Any(char.IsControl)))
                throw new ArgumentException("Invalid restrictive optional gate.");
        }

        var latest=history[0];
        // The existing policy remains authoritative for resource pressure and
        // hiring/budget recommendations. A hiring candidate count is NOT a
        // concurrency slot; this planner never changes either.
        var assessment=RacOperationalResourcePolicy.Evaluate(resourceLimits,latest,capacityLimits,capacity,now,requestedBudget);
        var accepted=0;
        for(var i=0;i<history.Length&&accepted<limits.RequiredHeadroomSamples;i++)
        {
            var sample=history[i];
            if(sample.SourceId!=latest.SourceId ||
                i>0&&history[i-1].ObservedUtc-sample.ObservedUtc<limits.MinimumSampleSpacing)
                break;
            var observed=i==0?assessment:RacOperationalResourcePolicy.Evaluate(resourceLimits,sample,
                capacityLimits,capacity,now,requestedBudget);
            if(observed.ResourceState!="HEADROOM")break;
            accepted++;
        }

        var reasons=new List<string>();
        if(accepted<limits.RequiredHeadroomSamples)reasons.Add("HEADROOM_NOT_SUSTAINED");
        if(assessment.DeferNonCriticalWork)reasons.Add(assessment.ResourceState=="PRESSURE"?
            "RESOURCE_PRESSURE":"RESOURCE_EVIDENCE_REQUIRED");
        var outstanding=canonical.Count(x=>x.Status is RacTaskStatus.Pending or RacTaskStatus.Running);
        if(latest.QueuedTasks!=outstanding)reasons.Add("QUEUE_SNAPSHOT_MISMATCH");
        if(assessment.CapacityRecommendation.OwnerApprovalRequired)reasons.Add("OWNER_BUDGET_APPROVAL_REQUIRED");

        var running=canonical.Where(x=>x.Status==RacTaskStatus.Running).ToArray();
        var pendingProtected=canonical.Where(x=>x.Status==RacTaskStatus.Pending&&
            (Classify(x)!=WorkKind.KnownOptional||x.Attempts>=RacTaskLifecycle.MaxAttempts)).ToArray();
        // Expired leases remain protected for recovery; this planner does not
        // free slots, finish, renew, recover, or kill any running task.
        var runningProtected=running.Count(x=>Classify(x)!=WorkKind.KnownOptional||x.LeaseUntilUtc<=now);
        var free=Math.Max(0,limits.MaxConcurrentTasks-running.Length);
        var reserve=Math.Max(Math.Max(0,limits.ReservedCriticalSlots-runningProtected),pendingProtected.Length);
        var available=reasons.Count==0?Math.Min(limits.MaxOptionalBatch,Math.Max(0,free-reserve)):0;
        if(available==0&&reasons.Count==0)reasons.Add("NO_OPTIONAL_SLOT");

        var busy=running.Concat(pendingProtected).Select(x=>x.Specialist).ToHashSet(StringComparer.Ordinal);
        var admitted=0;
        var decisions=new List<Decision>(canonical.Length);
        foreach(var task in canonical)
        {
            void Decide(string disposition,string reason)=>decisions.Add(new(task.Id,task.Specialist,disposition,reason));
            if(task.Status is RacTaskStatus.Completed or RacTaskStatus.Failed)
            {
                Decide("IGNORE_TERMINAL","TASK_TERMINAL");
                continue;
            }
            if(task.Status==RacTaskStatus.Running)
            {
                if(task.LeaseUntilUtc<=now)Decide("RECOVERY_REVIEW","EXPIRED_LEASE");
                else Decide("PRESERVE_RUNNING","ACTIVE_LEASE");
                continue;
            }
            if(task.Attempts>=RacTaskLifecycle.MaxAttempts)
            {
                Decide("TASK_REVIEW_REQUIRED","ATTEMPT_LIMIT");
                continue;
            }
            var kind=Classify(task);
            if(kind==WorkKind.KnownCritical)
            {
                Decide("PROTECT_CRITICAL_PENDING","CRITICAL_SCHEDULE");
                continue;
            }
            if(kind==WorkKind.UnknownProtected)
            {
                Decide("PROTECT_UNKNOWN_PENDING","UNCLASSIFIED_ROUTE");
                continue;
            }
            if(reasons.Count>0)Decide("DEFER_OPTIONAL",reasons[0]);
            else if(optionalDenials.TryGetValue(task.Id,out var denial))Decide("DEFER_OPTIONAL",denial);
            else if(busy.Contains(task.Specialist))Decide("DEFER_OPTIONAL","SPECIALIST_BUSY");
            else if(admitted>=available)Decide("DEFER_OPTIONAL","NO_OPTIONAL_SLOT");
            else
            {
                admitted++;
                busy.Add(task.Specialist);
                Decide("OPTIONAL_CANDIDATE","SUSTAINED_HEADROOM");
            }
        }
        return new(assessment,accepted,available,decisions.AsReadOnly(),reasons.AsReadOnly());
    }

    internal static bool IsKnownOptionalRoute(RacAgentTask task)=>Classify(task)==WorkKind.KnownOptional;

    private static WorkKind Classify(RacAgentTask task)
    {
        var known=RacSpecialistSchedulePlan.Entries.Any(x=>x.Leader==task.Leader&&
            x.Specialist==task.Specialist&&x.Activity==task.Description);
        if(!known)return WorkKind.UnknownProtected;
        return task.Description is "MARKET_DISCOVERY" or "QUANTITATIVE_RESEARCH"?
            WorkKind.KnownOptional:WorkKind.KnownCritical;
    }

    private static void ValidateTask(RacAgentTask task,DateTimeOffset now)
    {
        if(task.Id==Guid.Empty||!ValidId(task.Leader)||!ValidId(task.Specialist)||task.Leader==task.Specialist||
            string.IsNullOrWhiteSpace(task.Description)||task.Description.Length>4096||
            !Enum.IsDefined(task.Status)||task.UpdatedUtc==default||task.UpdatedUtc>now||
            task.Attempts<0||task.Attempts>RacTaskLifecycle.MaxAttempts)
            throw new ArgumentException("Invalid task planning evidence.");
        if(task.Status==RacTaskStatus.Running)
        {
            if(task.Attempts==0||task.LeaseId is null||task.LeaseId==Guid.Empty||
                task.LeaseUntilUtc is null||task.LeaseUntilUtc<=task.UpdatedUtc)
                throw new ArgumentException("Invalid running task lease.");
        }
        else if(task.LeaseId.HasValue||task.LeaseUntilUtc.HasValue)
            throw new ArgumentException("Unexpected lease on non-running task.");
    }

    private static bool ValidId(string? id)=>id is {Length:>0 and <=80}&&
        id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');
}
