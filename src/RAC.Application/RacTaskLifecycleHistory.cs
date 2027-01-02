namespace RAC.Application;

/// <summary>
/// Pure append-only declarations of task transitions. Neither a declaration nor
/// a validated history authenticates its producer, proves persistence or current
/// work, authorizes actions, or implies physical movement.
/// </summary>
public static class RacTaskLifecycleHistory
{
    public enum Kind { Claimed, Completed, Failed, LeaseExpired }
    public sealed record Event(Guid TaskId,string MemberId,int Attempt,Kind EventKind,DateTimeOffset OccurredUtc);

    public sealed class History
    {
        internal History(Guid taskId,string memberId,IEnumerable<Event> events)
        {
            TaskId=taskId;
            MemberId=memberId;
            Events=Array.AsReadOnly(events.ToArray());
        }
        public Guid TaskId { get; }
        public string MemberId { get; }
        public IReadOnlyList<Event> Events { get; }
        public bool OriginVerified=>false;
        public bool ActivityVerified=>false;
        public bool MovementInferred=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static History Create(Guid taskId,string memberId)
    {
        if(taskId==Guid.Empty || !ValidMemberId(memberId))
            throw new ArgumentException("Invalid task or member identity.");
        return new(taskId,memberId,[]);
    }

    public static History Append(History history,Event entry)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(entry);
        if(entry.TaskId==Guid.Empty || !ValidMemberId(entry.MemberId) ||
            entry.Attempt is <1 or >RacTaskLifecycle.MaxAttempts || !Enum.IsDefined(entry.EventKind) ||
            entry.OccurredUtc.Offset!=TimeSpan.Zero)
            throw new ArgumentException("Invalid task history declaration.");
        if(entry.TaskId!=history.TaskId || !string.Equals(entry.MemberId,history.MemberId,StringComparison.Ordinal))
            throw new InvalidOperationException("Task history identity mismatch.");

        var prior=history.Events.SingleOrDefault(e=>e.Attempt==entry.Attempt && e.EventKind==entry.EventKind);
        if(prior is not null)
        {
            if(prior!=entry)throw new InvalidOperationException("Conflicting task transition replay.");
            return history;
        }

        var last=history.Events.LastOrDefault();
        var valid=last is null
            ? entry.Attempt==1 && entry.EventKind==Kind.Claimed
            : entry.OccurredUtc>=last.OccurredUtc &&
              (last.EventKind==Kind.Claimed
                ? entry.Attempt==last.Attempt && entry.EventKind is Kind.Completed or Kind.Failed or Kind.LeaseExpired
                : last.EventKind==Kind.LeaseExpired && entry.Attempt==last.Attempt+1 && entry.EventKind==Kind.Claimed);
        if(!valid)throw new InvalidOperationException("Task history is not an adjacent transition.");
        return new(history.TaskId,history.MemberId,history.Events.Append(entry));
    }

    public static History Restore(Guid taskId,string memberId,IReadOnlyList<Event> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if(events.Count>2*RacTaskLifecycle.MaxAttempts)
            throw new InvalidOperationException("Task history exceeds its capacity.");
        var history=Create(taskId,memberId);
        foreach(var entry in events)
        {
            var next=Append(history,entry);
            if(ReferenceEquals(history,next))
                throw new InvalidOperationException("Persisted history contains a duplicate transition.");
            history=next;
        }
        return history;
    }

    private static bool ValidMemberId(string? value)=>
        value is {Length:>=1 and <=80} &&
        (value[0] is >= 'a' and <= 'z' or >= '0' and <= '9') &&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
}