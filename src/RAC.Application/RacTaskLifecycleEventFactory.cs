using static RAC.Application.RacTaskLifecycleHistory;

namespace RAC.Application;

/// <summary>Produces a minimal declaration only for an exact consultive route
/// and a transition matching the existing lifecycle. Persistence is not implied.</summary>
public static class RacTaskLifecycleEventFactory
{
    public static bool IsEligible(RacAgentTask task)=>
        task.Leader=="ana" && task.Specialist=="lucas" && task.Description=="EXCHANGE_HEALTH";

    public static Event? FromTransition(RacAgentTask before,RacAgentTask after,Kind kind)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if(before.Id!=after.Id || before.Leader!=after.Leader || before.Specialist!=after.Specialist ||
           before.Description!=after.Description)
            throw new InvalidOperationException("Task transition identity mismatch.");
        if(!IsEligible(before))return null;
        if(before.Id==Guid.Empty || before.UpdatedUtc.Offset!=TimeSpan.Zero || after.UpdatedUtc.Offset!=TimeSpan.Zero ||
           before.LeaseUntilUtc is {Offset:var beforeOffset} && beforeOffset!=TimeSpan.Zero ||
           after.LeaseUntilUtc is {Offset:var afterOffset} && afterOffset!=TimeSpan.Zero ||
           before.Attempts is <0 or >RacTaskLifecycle.MaxAttempts || after.UpdatedUtc<before.UpdatedUtc)
            throw new InvalidOperationException("Task transition boundary invalid.");

        RacAgentTask expected;
        if(kind==Kind.Claimed)
        {
            if(before.LeaseId is not null || before.LeaseUntilUtc is not null ||
               after.LeaseId is not Guid lease || lease==Guid.Empty)
                throw new InvalidOperationException("Invalid claim lease.");
            // Start generates a lease. Preserve the actual valid lease produced
            // by the caller and compare every other field to the lifecycle.
            expected=RacTaskLifecycle.Start(before,before.Specialist,after.UpdatedUtc) with{LeaseId=lease};
        }
        else
        {
            if(before.Attempts<1 || before.LeaseId is not Guid lease || lease==Guid.Empty ||
               before.LeaseUntilUtc is not DateTimeOffset expiry || expiry<=before.UpdatedUtc)
                throw new InvalidOperationException("Invalid prior task lease.");
            expected=kind switch
            {
                Kind.Completed=>RacTaskLifecycle.Finish(before,before.Specialist,lease,true,after.UpdatedUtc),
                Kind.Failed=>RacTaskLifecycle.Finish(before,before.Specialist,lease,false,after.UpdatedUtc),
                Kind.LeaseExpired=>RacTaskLifecycle.RecoverExpired(before,after.UpdatedUtc),
                _=>throw new InvalidOperationException("Unknown task transition.")
            };
        }
        if(expected!=after)
            throw new InvalidOperationException("Task transition differs from lifecycle.");
        return new(after.Id,after.Specialist,after.Attempts,kind,after.UpdatedUtc);
    }
}