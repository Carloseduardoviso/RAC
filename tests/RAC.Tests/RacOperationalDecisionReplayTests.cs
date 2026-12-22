using RAC.Application;

namespace RAC.Tests;

public sealed class RacOperationalDecisionReplayTests
{
    private static readonly DateTimeOffset At=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly TimeSpan Freshness=TimeSpan.FromMinutes(10);
    private static RacSafetyDiagnostics.Snapshot Snapshot(DateTimeOffset observed,bool locked=false,bool testnet=false)
        =>new(true,true,locked,observed,observed,true,testnet,false,0,0,0,observed);
    private static RacDiagnosticReplayEnvelope Observation(int id,DateTimeOffset observed,DateTimeOffset available,
        bool locked=false,bool testnet=false,string source="fixture")
        =>RacOperationalDecisionReplay.Seal(new(new Guid(id,0,0,new byte[8]),source,available,Snapshot(observed,locked,testnet)));
    private static RacDiagnosticReplayResult Replay(params RacDiagnosticReplayEnvelope[] events)
        =>RacOperationalDecisionReplay.Replay("fixture",At,Freshness,events);

    [Fact]
    public void LateKnownRiskLockChangesOnlyLaterReplayNeverEarlierDecision()
    {
        var healthy=Observation(1,At.AddMinutes(-3),At.AddMinutes(-3));
        var delayed=Observation(2,At.AddMinutes(-2),At.AddMinutes(1),locked:true);
        var early=Replay(healthy,delayed);
        Assert.Equal("REPLAYED_SYNTHETIC_DIAGNOSTIC",early.Status);
        Assert.Equal("OK",early.DiagnosticStatus);
        Assert.Empty(early.IncidentCodes);
        Assert.Equal(Replay(healthy).ReplaySha256,early.ReplaySha256);
        var later=RacOperationalDecisionReplay.Replay("fixture",At.AddMinutes(1),Freshness,[delayed,healthy]);
        Assert.Equal("CRITICAL",later.DiagnosticStatus);
        Assert.Contains("PAPER_RISK_LOCK",later.IncidentCodes);
        Assert.NotEqual(early.ReplaySha256,later.ReplaySha256);
        Assert.False(later.HistoricalDecisionAuthenticated);
        Assert.False(later.OriginVerified);
        Assert.False(later.RiskChangeAuthorized);
        Assert.False(later.RuntimeActionAuthorized);
        Assert.False(later.TradingAuthorized);
    }

    [Fact]
    public void FreshnessOfCycleAndMonitorIsMeasuredAtDecisionNotSampleTime()
    {
        var healthyAtSample=Observation(1,At.AddMinutes(-6),At.AddMinutes(-6));
        var r=Replay(healthyAtSample);
        Assert.Equal("ATTENTION",r.DiagnosticStatus);
        Assert.Contains("PAPER_CYCLE_STALE",r.IncidentCodes);
        Assert.Contains("MONITOR_SAMPLE_STALE",r.IncidentCodes);
        Assert.Equal(healthyAtSample.Observation.Id,r.ObservationId);
    }

    [Fact]
    public void MissingOrOldSnapshotCannotClaimHealthyStatus()
    {
        var old=Observation(1,At.AddMinutes(-11),At.AddMinutes(-11));
        Assert.Equal("NO_HISTORICAL_OBSERVATION",Replay().Status);
        var stale=Replay(old);
        Assert.Equal("STALE_HISTORICAL_OBSERVATION",stale.Status);
        Assert.Null(stale.DiagnosticStatus);
        Assert.Empty(stale.IncidentCodes);
        Assert.Null(Replay().DiagnosticStatus);
    }

    [Fact]
    public void LateOlderObservationCannotReplaceNewestKnownObservation()
    {
        var newest=Observation(1,At.AddMinutes(-1),At.AddMinutes(-1));
        var older=Observation(2,At.AddMinutes(-4),At,locked:true,testnet:true);
        var r=Replay(older,newest,newest);
        Assert.Equal(newest.Observation.Id,r.ObservationId);
        Assert.Equal("OK",r.DiagnosticStatus);
        Assert.Equal(r.ReplaySha256,Replay(newest,older).ReplaySha256);
    }

    [Fact]
    public void AmbiguityAndDigestMismatchFailClosedWithoutFallback()
    {
        var previous=Observation(1,At.AddMinutes(-4),At.AddMinutes(-4));
        var a=Observation(2,At.AddMinutes(-2),At.AddMinutes(-2),locked:true);
        var b=Observation(3,At.AddMinutes(-2),At.AddMinutes(-1));
        var ambiguous=Replay(previous,a,b);
        Assert.Equal("AMBIGUOUS_HISTORICAL_OBSERVATION",ambiguous.Status);
        Assert.Null(ambiguous.DiagnosticStatus);
        var bad=a with {EnvelopeSha256="altered"};
        var mismatch=Replay(previous,bad);
        Assert.Equal("INVALID_HISTORICAL_EVIDENCE",mismatch.Status);
        Assert.Null(mismatch.DiagnosticStatus);
        var collision=RacOperationalDecisionReplay.Seal(a.Observation with {Snapshot=a.Observation.Snapshot with {PaperRiskLocked=false}});
        Assert.Equal("CONFLICTING_HISTORICAL_IDENTITY",Replay(previous,a,collision).Status);
    }

    [Fact]
    public void FutureOrForeignMalformedRecordsDoNotLeakIntoDecision()
    {
        var healthy=Observation(1,At.AddMinutes(-1),At.AddMinutes(-1));
        var future=Observation(2,At,At.AddMinutes(1)) with {EnvelopeSha256="invalid"};
        var foreign=Observation(3,At.AddMinutes(-1),At.AddMinutes(-1),source:"foreign") with {EnvelopeSha256="invalid"};
        var r=Replay(healthy,future,foreign);
        Assert.Equal(Replay(healthy).ReplaySha256,r.ReplaySha256);
    }

    [Fact]
    public void RejectsInvalidObservationsAndUnboundedReplay()
    {
        var a=Observation(1,At,At);
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.Seal(a.Observation with {AvailableUtc=At.AddSeconds(-1)}));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.Seal(a.Observation with {Snapshot=Snapshot(At) with {OpenPaperAlerts=-1}}));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.Seal(a.Observation with {Snapshot=Snapshot(At) with {LastPaperCycleUtc=At.AddSeconds(1)}}));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.Replay("fixture",At,TimeSpan.Zero,[a]));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.Replay("fixture",At,TimeSpan.FromDays(2),[a]));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.Replay("https://host",At,Freshness,[a]));
    }

    [Fact]
    public void SyntheticTestnetEnabledRemainsDiagnosticCriticalWithoutAction()
    {
        var r=Replay(Observation(1,At.AddMinutes(-1),At,testnet:true));
        Assert.Equal("CRITICAL",r.DiagnosticStatus);
        Assert.Contains("TESTNET_UNEXPECTEDLY_ENABLED",r.IncidentCodes);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.RuntimeActionAuthorized);
    }
}
