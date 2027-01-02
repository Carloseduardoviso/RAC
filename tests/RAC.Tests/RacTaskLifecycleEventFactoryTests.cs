using RAC.Application;
using static RAC.Application.RacTaskLifecycleHistory;

namespace RAC.Tests;

public sealed class RacTaskLifecycleEventFactoryTests
{
    private static readonly DateTimeOffset Now=new(2027,1,2,1,30,0,TimeSpan.Zero);
    private static RacAgentTask Pending()=>RacTaskLifecycle.Create("ana","lucas","EXCHANGE_HEALTH",Now);
    private static RacAgentTask Running(RacAgentTask pending)=>RacTaskLifecycle.Start(pending,"lucas",Now.AddSeconds(1));

    [Fact]
    public void ExactConsultiveRouteProducesMinimalClaimAndCompletion()
    {
        var pending=Pending();
        var running=Running(pending);
        Assert.True(RacTaskLifecycleEventFactory.IsEligible(pending));
        var claim=RacTaskLifecycleEventFactory.FromTransition(pending,running,Kind.Claimed);
        Assert.Equal(new Event(pending.Id,"lucas",1,Kind.Claimed,running.UpdatedUtc),claim);
        var finished=RacTaskLifecycle.Finish(running,"lucas",running.LeaseId!.Value,true,Now.AddSeconds(2));
        Assert.Equal(new Event(pending.Id,"lucas",1,Kind.Completed,finished.UpdatedUtc),
            RacTaskLifecycleEventFactory.FromTransition(running,finished,Kind.Completed));
        Assert.Equal(new[]{"Attempt","EventKind","MemberId","OccurredUtc","TaskId"},
            typeof(Event).GetProperties().Select(x=>x.Name).Order().ToArray());
    }

    [Fact]
    public void UnknownOrNearMatchRouteProducesNoEvent()
    {
        foreach(var pending in new[]{Pending() with {Description="EXCHANGE_HEALTH:fixture"},
            Pending() with {Leader="Ana"},Pending() with {Specialist="Lucas"},
            RacTaskLifecycle.Create("rebeca","daniel","MARKET_DISCOVERY",Now)})
        {
            Assert.False(RacTaskLifecycleEventFactory.IsEligible(pending));
            var next=RacTaskLifecycle.Start(pending,pending.Specialist,Now.AddSeconds(1));
            Assert.Null(RacTaskLifecycleEventFactory.FromTransition(pending,next,Kind.Claimed));
        }
    }

    [Fact]
    public void ForgedIdentityAttemptLeaseAndTimeAreRejected()
    {
        var pending=Pending();var running=Running(pending);
        foreach(var bad in new[]{running with {Id=Guid.NewGuid()},running with {Description="Other"},
            running with {Attempts=2},running with {LeaseId=Guid.Empty},
            running with {LeaseUntilUtc=running.LeaseUntilUtc!.Value.AddSeconds(1)},
            running with {UpdatedUtc=Now.AddSeconds(-1)},
            running with {UpdatedUtc=running.UpdatedUtc.ToOffset(TimeSpan.FromHours(-4))}})
            Assert.Throws<InvalidOperationException>(()=>RacTaskLifecycleEventFactory.FromTransition(pending,bad,Kind.Claimed));
        Assert.Throws<InvalidOperationException>(()=>RacTaskLifecycleEventFactory.FromTransition(pending,running,Kind.Completed));
        Assert.Throws<InvalidOperationException>(()=>RacTaskLifecycleEventFactory.FromTransition(pending,running with {Status=RacTaskStatus.Completed},Kind.Claimed));
    }

    [Fact]
    public void ExplicitFailureAndExpirationAreDifferentEvenAtExhaustion()
    {
        var pending=Pending();var running=Running(pending);
        var failed=RacTaskLifecycle.Finish(running,"lucas",running.LeaseId!.Value,false,Now.AddSeconds(2));
        Assert.Equal(Kind.Failed,RacTaskLifecycleEventFactory.FromTransition(running,failed,Kind.Failed)!.EventKind);
        for(var i=1;i<=RacTaskLifecycle.MaxAttempts;i++)
        {
            var expiry=RacTaskLifecycle.RecoverExpired(running,running.LeaseUntilUtc!.Value);
            var ev=RacTaskLifecycleEventFactory.FromTransition(running,expiry,Kind.LeaseExpired)!;
            Assert.Equal(i,ev.Attempt);Assert.Equal(Kind.LeaseExpired,ev.EventKind);
            Assert.Throws<InvalidOperationException>(()=>RacTaskLifecycleEventFactory.FromTransition(running,expiry,Kind.Failed));
            if(i<RacTaskLifecycle.MaxAttempts)running=RacTaskLifecycle.Start(expiry,"lucas",expiry.UpdatedUtc);
        }
    }

    [Fact]
    public void RenewalIsNotAClaimOrCompletion()
    {
        var running=Running(Pending());var renewed=RacTaskLifecycle.Renew(running,"lucas",running.LeaseId!.Value,Now.AddSeconds(3));
        foreach(var kind in Enum.GetValues<Kind>())
            Assert.Throws<InvalidOperationException>(()=>RacTaskLifecycleEventFactory.FromTransition(running,renewed,kind));
    }
}