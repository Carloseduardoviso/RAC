using RAC.Application;

namespace RAC.Tests;

public sealed class RacOperationalWorkPlannerTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static RacOperationalWorkPlanner.Limits Limits() => new(4,1,2,2,TimeSpan.FromSeconds(5));
    private static RacOperationalResourcePolicy.Limits ResourceLimits() =>
        new(TimeSpan.FromMinutes(5),80,85,90,75,80,20,false);
    private static RacOrganizationCapacityPolicy.Limits CapacityLimits() => new(100,5,TimeSpan.FromHours(1),2);
    private static RacOrganizationCapacityPolicy.Snapshot Capacity() => new(60,20,2,1,4,2,Now.AddHours(-2));
    private static RacOperationalResourcePolicy.Snapshot Sample(int queued,DateTimeOffset time) =>
        new("fixture-host",time,40,50,60,null,null,queued,2,1);
    private static RacOperationalResourcePolicy.Snapshot[] Healthy(int queued) =>
        [Sample(queued,Now.AddSeconds(-20)),Sample(queued,Now.AddSeconds(-10))];

    private static RacAgentTask Pending(string leader,string specialist,string description,int age=5) =>
        new(Guid.NewGuid(),leader,specialist,description,RacTaskStatus.Pending,0,Now.AddMinutes(-age),null,null);
    private static RacAgentTask Daniel(int age=5)=>Pending("rebeca","daniel","MARKET_DISCOVERY",age);
    private static RacAgentTask Gabriel(int age=5)=>Pending("rebeca","gabriel","QUANTITATIVE_RESEARCH",age);
    private static RacAgentTask Risk()=>Pending("carlos","rafael","CAPITAL_ANALYSIS");
    private static RacAgentTask Running(RacAgentTask task,bool expired=false)=>task with
    {
        Status=RacTaskStatus.Running,Attempts=1,LeaseId=Guid.NewGuid(),
        LeaseUntilUtc=expired?Now.AddSeconds(-1):Now.AddMinutes(1)
    };
    private static RacOperationalWorkPlanner.Plan Plan(IReadOnlyList<RacAgentTask> tasks,
        IReadOnlyList<RacOperationalResourcePolicy.Snapshot>? samples=null,
        RacOperationalWorkPlanner.Limits? limits=null,long budget=100) =>
        RacOperationalWorkPlanner.Evaluate(limits??Limits(),ResourceLimits(),
            samples??Healthy(tasks.Count(x=>x.Status is RacTaskStatus.Pending or RacTaskStatus.Running)),
            CapacityLimits(),Capacity(),Now,budget,tasks);

    [Fact]
    public void SustainedHeadroomSuggestsOldestOptionalTasksButNeverTwoForOneSpecialist()
    {
        var first=Daniel(10);
        var duplicateSpecialist=Daniel(8);
        var other=Gabriel(6);
        var risk=Risk();
        var plan=Plan([other,duplicateSpecialist,risk,first]);
        Assert.Equal(2,plan.HeadroomSamplesAccepted);
        Assert.Equal(2,plan.AvailableOptionalSlots);
        Assert.Equal(new[]{first.Id,other.Id},plan.Decisions.Where(x=>x.Disposition=="OPTIONAL_CANDIDATE").Select(x=>x.TaskId));
        Assert.Equal("SPECIALIST_BUSY",Assert.Single(plan.Decisions,x=>x.TaskId==duplicateSpecialist.Id).Reason);
        Assert.Equal("PROTECT_CRITICAL_PENDING",Assert.Single(plan.Decisions,x=>x.TaskId==risk.Id).Disposition);
        Assert.False(plan.ExecutionAuthorized);
        Assert.False(plan.SuspensionAuthorized);
        Assert.False(plan.TradingAuthorized);
    }

    [Fact]
    public void ConcurrentLimitAndCriticalReservationPreventOptionalAdmission()
    {
        var running=Running(Daniel());
        var optional=Gabriel();
        var risk=Risk();
        var unknown=Pending("ana","future-specialist","RECOVERY");
        var plan=Plan([running,optional,risk,unknown],limits:Limits() with {MaxConcurrentTasks=2});
        Assert.Equal(0,plan.AvailableOptionalSlots);
        Assert.Equal("PRESERVE_RUNNING",Assert.Single(plan.Decisions,x=>x.TaskId==running.Id).Disposition);
        Assert.Equal("DEFER_OPTIONAL",Assert.Single(plan.Decisions,x=>x.TaskId==optional.Id).Disposition);
        Assert.Equal("PROTECT_CRITICAL_PENDING",Assert.Single(plan.Decisions,x=>x.TaskId==risk.Id).Disposition);
        Assert.Equal("PROTECT_UNKNOWN_PENDING",Assert.Single(plan.Decisions,x=>x.TaskId==unknown.Id).Disposition);
    }

    [Fact]
    public void PressureNeverSuggestsStoppingRunningWorkOrIgnoringRecovery()
    {
        var running=Running(Daniel(),expired:true);
        var optional=Gabriel();
        var risk=Risk();
        var history=Healthy(3);
        history[1]=history[1] with {CpuPercent=90m};
        var plan=Plan([running,optional,risk],history);
        Assert.Equal("PRESSURE",plan.ResourceAssessment.ResourceState);
        Assert.Equal(0,plan.AvailableOptionalSlots);
        Assert.Equal("RECOVERY_REVIEW",Assert.Single(plan.Decisions,x=>x.TaskId==running.Id).Disposition);
        Assert.Equal("DEFER_OPTIONAL",Assert.Single(plan.Decisions,x=>x.TaskId==optional.Id).Disposition);
        Assert.Equal("PROTECT_CRITICAL_PENDING",Assert.Single(plan.Decisions,x=>x.TaskId==risk.Id).Disposition);
        Assert.False(plan.SuspensionAuthorized);
    }

    [Fact]
    public void OneGoodSampleDuplicateRecentPressureOrChangedSourceDoNotPermitResume()
    {
        var task=Gabriel();
        var healthy=Healthy(1);
        foreach(var samples in new[]{
            new[]{healthy[1]},
            new[]{healthy[1],healthy[1]},
            new[]{healthy[0] with {CpuPercent=90m},healthy[1]},
            new[]{healthy[0] with {SourceId="different-host"},healthy[1]},
            new[]{healthy[0] with {ObservedUtc=healthy[1].ObservedUtc.AddSeconds(-1)},healthy[1]}
        })
        {
            var plan=Plan([task],samples);
            Assert.Equal("HEADROOM",plan.ResourceAssessment.ResourceState);
            Assert.Contains("HEADROOM_NOT_SUSTAINED",plan.Reasons);
            Assert.Equal(0,plan.AvailableOptionalSlots);
        }
    }

    [Fact]
    public void InconsistentQueueEvidenceOrOwnerBudgetApprovalCannotAdmitOptionalWork()
    {
        var task=Gabriel();
        var mismatch=Plan([task],Healthy(2));
        Assert.Contains("QUEUE_SNAPSHOT_MISMATCH",mismatch.Reasons);
        Assert.Equal(0,mismatch.AvailableOptionalSlots);
        var owner=Plan([task],budget:101);
        Assert.True(owner.ResourceAssessment.CapacityRecommendation.OwnerApprovalRequired);
        Assert.Equal(0,owner.AvailableOptionalSlots);
        // Existing workers can have optional proposals even if no new agent
        // hiring slots are available. Compute units are not task concurrency.
        var noHiring=Plan([task],budget:60);
        Assert.Equal("NO_AVAILABLE_CAPACITY",noHiring.ResourceAssessment.CapacityRecommendation.Reason);
        Assert.Equal("OPTIONAL_CANDIDATE",Assert.Single(noHiring.Decisions).Disposition);
    }

    [Fact]
    public void OnlyExplicitKnownResearchRoutesAreOptionalAndExhaustedPendingTaskIsProtected()
    {
        var linked=Pending("rebeca","gabriel","QUANTITATIVE_RESEARCH:linked");
        var exhausted=Daniel() with {Attempts=RacTaskLifecycle.MaxAttempts};
        var legit=Gabriel();
        var plan=Plan([linked,exhausted,legit]);
        Assert.Equal("PROTECT_UNKNOWN_PENDING",Assert.Single(plan.Decisions,x=>x.TaskId==linked.Id).Disposition);
        Assert.Equal("TASK_REVIEW_REQUIRED",Assert.Single(plan.Decisions,x=>x.TaskId==exhausted.Id).Disposition);
        Assert.Equal("SPECIALIST_BUSY",Assert.Single(plan.Decisions,x=>x.TaskId==legit.Id).Reason);
    }

    [Fact]
    public void ExactDuplicatesIdempotentAndConflictingOrImpossibleInputsRejectWithoutExecution()
    {
        var task=Daniel();
        var done=Gabriel() with {Status=RacTaskStatus.Completed,Attempts=1};
        var plan=Plan([task,task,done],Healthy(1));
        Assert.Equal(2,plan.Decisions.Count);
        Assert.Equal("IGNORE_TERMINAL",Assert.Single(plan.Decisions,x=>x.TaskId==done.Id).Disposition);
        Assert.Throws<ArgumentException>(()=>Plan([task,task with {Description="ALTERED"}],Healthy(1)));
        Assert.Throws<ArgumentException>(()=>Plan([task with {UpdatedUtc=Now.AddSeconds(1)}],Healthy(1)));
        Assert.Throws<ArgumentException>(()=>Plan([task with {Status=RacTaskStatus.Running}],Healthy(1)));
        var samples=Healthy(1);
        Assert.Throws<ArgumentException>(()=>Plan([task],[samples[0],samples[1],samples[1] with {CpuPercent=70}]));
    }
}
