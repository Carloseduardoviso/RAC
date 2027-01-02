using RAC.Application;
using static RAC.Application.RacTaskLifecycleHistory;

namespace RAC.Tests;

public sealed class RacTaskLifecycleHistoryTests
{
    private static readonly Guid Id = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset Now = new(2027,1,2,1,30,0,TimeSpan.Zero);
    private static Event Entry(Kind kind=Kind.Claimed,int attempt=1,int minute=0) =>
        new(Id,"fixture-member-alpha",attempt,kind,Now.AddMinutes(minute));
    private static History Empty()=>Create(Id,"fixture-member-alpha");

    [Fact]
    public void ExactReplayRetainsImmutableOriginalAndConflictsFailClosed()
    {
        var empty=Empty();
        var claim=Append(empty,Entry());
        Assert.Empty(empty.Events);
        Assert.Single(claim.Events);
        Assert.Same(claim,Append(claim,Entry()));
        Assert.Throws<InvalidOperationException>(()=>Append(claim,Entry(minute:1)));
        Assert.Throws<InvalidOperationException>(()=>Append(claim,Entry() with {MemberId="fixture-member-beta"}));
        Assert.Throws<InvalidOperationException>(()=>Append(claim,Entry() with {TaskId=Guid.NewGuid()}));
        Assert.False(claim.ExecutionAuthorized);
        Assert.False(claim.TradingAuthorized);
        Assert.False(claim.MovementInferred);
    }

    [Fact]
    public void CompletedAndFailedAreMutuallyExclusiveTerminalOutcomes()
    {
        foreach(var kind in new[]{Kind.Completed,Kind.Failed})
        {
            var started=Append(Empty(),Entry());
            var terminal=Append(started,Entry(kind,minute:1));
            Assert.Equal(kind,terminal.Events[1].EventKind);
            Assert.Same(terminal,Append(terminal,Entry(kind,minute:1)));
            Assert.Same(terminal,Append(terminal,Entry()));
            Assert.Throws<InvalidOperationException>(()=>Append(terminal,Entry(kind==Kind.Completed?Kind.Failed:Kind.Completed,minute:2)));
            Assert.Throws<InvalidOperationException>(()=>Append(terminal,Entry(Kind.LeaseExpired,minute:2)));
            Assert.Throws<InvalidOperationException>(()=>Append(terminal,Entry(attempt:2,minute:2)));
        }
    }

    [Fact]
    public void ExpirationRequiresNewAttemptAndNeverManufacturesCompletion()
    {
        var history=Empty();
        for(int attempt=1;attempt<=RacTaskLifecycle.MaxAttempts;attempt++)
        {
            history=Append(history,Entry(attempt:attempt,minute:attempt*10));
            history=Append(history,Entry(Kind.LeaseExpired,attempt,attempt*10+5));
            Assert.DoesNotContain(history.Events,x=>x.EventKind==Kind.Completed||x.EventKind==Kind.Failed);
            Assert.Throws<InvalidOperationException>(()=>Append(history,Entry(Kind.Completed,attempt,attempt*10+6)));
        }
        Assert.Equal(6,history.Events.Count);
        Assert.Throws<ArgumentException>(()=>Append(history,Entry(attempt:4,minute:40)));
    }

    [Fact]
    public void MissingClaimsOrAttemptGapsRejectRatherThanBackfillHistory()
    {
        Assert.Throws<InvalidOperationException>(()=>Append(Empty(),Entry(Kind.Completed)));
        Assert.Throws<InvalidOperationException>(()=>Append(Empty(),Entry(attempt:2)));
        var claim=Append(Empty(),Entry());
        Assert.Throws<InvalidOperationException>(()=>Append(claim,Entry(attempt:2,minute:1)));
        var expiry=Append(claim,Entry(Kind.LeaseExpired,minute:5));
        Assert.Throws<InvalidOperationException>(()=>Append(expiry,Entry(attempt:3,minute:6)));
        Assert.Throws<InvalidOperationException>(()=>Append(expiry,Entry(attempt:2,minute:4)));
    }

    [Fact]
    public void CanonicalIdentityUtcAndBoundariesAreRequired()
    {
        Assert.Throws<ArgumentException>(()=>Create(Guid.Empty,"fixture-member-alpha"));
        Assert.Throws<ArgumentException>(()=>Create(Id,"Human Display Name"));
        Assert.Throws<ArgumentException>(()=>Create(Id,"fixture-member-alpha "));
        Assert.Throws<ArgumentException>(()=>Append(Empty(),Entry() with {OccurredUtc=Now.ToOffset(TimeSpan.FromHours(-4))}));
        Assert.Throws<ArgumentException>(()=>Append(Empty(),Entry(attempt:0)));
        Assert.Throws<ArgumentException>(()=>Append(Empty(),Entry() with {EventKind=(Kind)99}));
    }

    [Fact]
    public void RestoreRequiresOrderedUniqueHistoryAndReturnsReadOnlyCopies()
    {
        var claim=Entry();
        var end=Entry(Kind.Completed,minute:1);
        Event[] source=[claim,end];
        var restored=Restore(Id,"fixture-member-alpha",source);
        source[1]=Entry(Kind.Failed,minute:1);
        Assert.Equal(end,restored.Events[1]);
        Assert.Throws<NotSupportedException>(()=>((IList<Event>)restored.Events)[0]=end);
        Assert.Throws<InvalidOperationException>(()=>Restore(Id,"fixture-member-alpha",[claim,claim,end]));
        Assert.Throws<InvalidOperationException>(()=>Restore(Id,"fixture-member-alpha",[end,claim]));
    }
}