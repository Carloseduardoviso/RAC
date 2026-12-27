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

    [Fact]
    public void TimelineUsesOnlyEvidenceKnownAtEachCutAndReportsKnownAdjacentIncidentChanges()
    {
        var healthy=Observation(1,At.AddMinutes(-1),At.AddMinutes(-1));
        var delayed=Observation(2,At.AddMinutes(1),At.AddMinutes(2),locked:true);
        var restored=Observation(3,At.AddMinutes(3),At.AddMinutes(3));
        DateTimeOffset[] cuts=[At,At.AddMinutes(1),At.AddMinutes(2),At.AddMinutes(3)];
        RacDiagnosticReplayEnvelope[] observations=[healthy,delayed,restored];

        var timeline=RacOperationalDecisionReplay.ReplayTimeline("fixture",cuts,Freshness,observations);
        Assert.Equal(4,timeline.Points.Count);
        for(var i=0;i<cuts.Length;i++)
        {
            Assert.Equal(cuts[i],timeline.Points[i].Replay.DecisionUtc);
            Assert.Equal(RacOperationalDecisionReplay.Replay("fixture",cuts[i],Freshness,observations).ReplaySha256,
                timeline.Points[i].Replay.ReplaySha256);
        }

        Assert.False(timeline.Points[0].IncidentTransitionKnown);
        Assert.Empty(timeline.Points[0].AddedIncidentCodes);
        Assert.Empty(timeline.Points[0].ClearedIncidentCodes);
        Assert.True(timeline.Points[1].IncidentTransitionKnown);
        Assert.Equal("OK",timeline.Points[1].Replay.DiagnosticStatus);
        Assert.Empty(timeline.Points[1].AddedIncidentCodes);
        Assert.Empty(timeline.Points[1].ClearedIncidentCodes);

        Assert.True(timeline.Points[2].IncidentTransitionKnown);
        Assert.Equal("CRITICAL",timeline.Points[2].Replay.DiagnosticStatus);
        Assert.Equal(new[]{"PAPER_RISK_LOCK"},timeline.Points[2].AddedIncidentCodes);
        Assert.Empty(timeline.Points[2].ClearedIncidentCodes);
        Assert.True(timeline.Points[3].IncidentTransitionKnown);
        Assert.Equal("OK",timeline.Points[3].Replay.DiagnosticStatus);
        Assert.Empty(timeline.Points[3].AddedIncidentCodes);
        Assert.Equal(new[]{"PAPER_RISK_LOCK"},timeline.Points[3].ClearedIncidentCodes);

        Assert.False(timeline.HistoricalDecisionAuthenticated);
        Assert.False(timeline.OriginVerified);
        Assert.False(timeline.RiskChangeAuthorized);
        Assert.False(timeline.RuntimeActionAuthorized);
        Assert.False(timeline.TradingAuthorized);
    }

    [Fact]
    public void UnusableDiagnosticDoesNotClaimIncidentResolutionOrBridgeEvidenceGap()
    {
        var locked=Observation(1,At,At,locked:true);
        var restored=Observation(2,At.AddMinutes(12),At.AddMinutes(12));
        var timeline=RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [At.AddMinutes(-1),At,At.AddMinutes(11),At.AddMinutes(12)],Freshness,[locked,restored]);

        Assert.Equal("NO_HISTORICAL_OBSERVATION",timeline.Points[0].Replay.Status);
        Assert.Equal("CRITICAL",timeline.Points[1].Replay.DiagnosticStatus);
        Assert.Equal("STALE_HISTORICAL_OBSERVATION",timeline.Points[2].Replay.Status);
        Assert.Equal("OK",timeline.Points[3].Replay.DiagnosticStatus);
        foreach(var point in timeline.Points)
        {
            Assert.False(point.IncidentTransitionKnown);
            Assert.Empty(point.AddedIncidentCodes);
            Assert.Empty(point.ClearedIncidentCodes);
        }

        // A later conflicting identity must fail closed at that cut, never rewrite the earlier point.
        var bad=RacOperationalDecisionReplay.Seal(locked.Observation with
        {
            AvailableUtc=At.AddMinutes(1), Snapshot=Snapshot(At)
        });
        var conflict=RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [At,At.AddMinutes(1)],Freshness,[locked,bad]);
        Assert.Equal(Replay(locked).ReplaySha256,conflict.Points[0].Replay.ReplaySha256);
        Assert.Equal("CONFLICTING_HISTORICAL_IDENTITY",conflict.Points[1].Replay.Status);
        Assert.False(conflict.Points[1].IncidentTransitionKnown);
        Assert.Empty(conflict.Points[1].ClearedIncidentCodes);
    }

    [Fact]
    public void TimelineFingerprintIsCanonicalAndExcludesUnknowableFutureAndForeignEvidence()
    {
        var healthy=Observation(1,At.AddMinutes(-1),At.AddMinutes(-1));
        var later=Observation(2,At.AddMinutes(1),At.AddMinutes(1),locked:true);
        var future=Observation(3,At.AddMinutes(1),At.AddMinutes(3)) with {EnvelopeSha256="invalid"};
        var foreign=Observation(4,At,At,source:"foreign") with {EnvelopeSha256="invalid"};
        var expected=RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [At,At.AddMinutes(2)],Freshness,[healthy,later]);
        var reordered=RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [At.AddMinutes(2).ToOffset(TimeSpan.FromHours(-4)),At.ToOffset(TimeSpan.FromHours(3))],
            Freshness,[foreign,later,future,healthy,healthy]);

        Assert.Equal(expected.TimelineSha256,reordered.TimelineSha256);
        Assert.Equal(expected.Points.Select(p=>p.Replay.ReplaySha256),
            reordered.Points.Select(p=>p.Replay.ReplaySha256));
        Assert.All(reordered.Points,p=>Assert.Equal(TimeSpan.Zero,p.Replay.DecisionUtc.Offset));

        var differentCut=RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [At,At.AddMinutes(1)],Freshness,[healthy,later]);
        Assert.NotEqual(expected.TimelineSha256,differentCut.TimelineSha256);
        var differentEvidence=RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [At,At.AddMinutes(2)],Freshness,[healthy]);
        Assert.NotEqual(expected.TimelineSha256,differentEvidence.TimelineSha256);
        Assert.Equal(expected.Points[0].Replay.ReplaySha256,differentEvidence.Points[0].Replay.ReplaySha256);
    }

    [Fact]
    public void TimelineRejectsDuplicateUtcCutsInvalidBoundariesAndUnboundedCrossProduct()
    {
        var item=Observation(1,At,At);
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.ReplayTimeline("fixture",[At],Freshness,[item]));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [At,At.ToOffset(TimeSpan.FromHours(-4))],Freshness,[item]));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [default,At],Freshness,[item]));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [At,At.AddSeconds(1)],TimeSpan.FromDays(2),[item]));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.ReplayTimeline("https://host",
            [At,At.AddSeconds(1)],Freshness,[item]));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.ReplayTimeline("fixture",
            Enumerable.Range(0,257).Select(i=>At.AddSeconds(i)).ToArray(),Freshness,[item]));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.ReplayTimeline("fixture",
            [At,At.AddSeconds(1)],Freshness,Enumerable.Repeat(item,10001).ToArray()));
        Assert.Throws<ArgumentException>(()=>RacOperationalDecisionReplay.ReplayTimeline("fixture",
            Enumerable.Range(0,101).Select(i=>At.AddSeconds(i)).ToArray(),Freshness,Enumerable.Repeat(item,1000).ToArray()));
    }
}
