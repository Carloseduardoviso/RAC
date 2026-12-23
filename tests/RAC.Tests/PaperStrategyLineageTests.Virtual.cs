using RAC.Application;
using RAC.Domain;

namespace RAC.Tests;

public sealed partial class PaperStrategyLineageTests
{
    // Purely virtual, declared fixture. It neither replays market candles into
    // a strategy nor records or authenticates a research approval. Real time,
    // runtime accounts, SQL and all order paths are outside this test.
    private static readonly Guid VirtualRunId=Guid.Parse("8215c9ab-6fd8-4314-9325-728389e8a401");
    private static readonly Guid VirtualApprovalId=Guid.Parse("b1cbbd57-88d2-4d70-8fbe-2b91bd616bc1");
    private static readonly string VirtualRisk=new('D',64);
    private static PaperStrategyLineage.ResearchReview VirtualReview()
    {
        var review=Review();
        return review with {Approval=review.Approval with {ApprovalId=VirtualApprovalId}};
    }

    private static string VirtualCohort(PaperStrategyLineage.ResearchReview review)=>Hash(new {
        ManifestId=review.HistoricalManifestId,
        FreezeIds=review.Records.Select(x=>x.FreezeId).Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray(),
        EvidenceDigests=review.Records.Select(x=>x.Digest).OrderBy(x=>x,StringComparer.Ordinal).ToArray()
    });

    private static PaperStrategyLineage.ResearchReview RejectedVirtualReview(PaperStrategyLineage.ResearchReview review)
    {
        var records=review.Records.Select(row=>{
            var first=row.Evidence.Month==review.Window.Start;
            var evidence=row.Evidence with {Trades=first?3:0,Profit=0m,Loss=first?10m:0m};
            return row with {Evidence=evidence,Digest=IndependentResearchArchiveEvidence.Digest(row.ExecutionId,row.FreezeId,evidence)};
        }).ToArray();
        var rejected=review with {Records=records};
        return rejected with {Approval=rejected.Approval with {
            CohortDigest=IndependentResearchHumanApproval.Digest(VirtualCohort(rejected),records.Select(x=>x.Evidence).ToArray())
        }};
    }

    private sealed record VirtualCapture(
        PaperCaptureLineagePreflight.Anchor Anchor,PaperExecutionCapture.Manifest Manifest,
        PaperCaptureLineagePreflight.RawInput[] Inputs,PaperExecutionCapture.Proof[] Proofs,
        PaperStrategyLineage.Run Run);

    private static VirtualCapture CaptureVirtualPaper(bool blockedLast=false)
    {
        var run=new PaperStrategyLineage.Run(VirtualRunId,"synthetic-paper-version",Implementation,Reviewed.AddMinutes(1));
        PaperAccount Account(DateTimeOffset updated,DateTimeOffset? cycle,decimal cash,decimal equity,int entries,bool blocked)
            =>new() {Id=1,CashBrl=cash,TotalContributionsBrl=100m,PeakEquityBrl=Math.Max(100m,equity),
                DailyStartEquityBrl=100m,CurrentDayUtc=DateOnly.FromDateTime(updated.UtcDateTime),
                NextContributionUtc=Reviewed.AddDays(30),UpdatedUtc=updated,Running=!blocked,RiskLocked=blocked,
                RiskReason=blocked?"SYNTHETIC_LOCK":"",LastEquityBrl=equity,EntriesToday=entries,LastCycleUtc=cycle};
        var initial=new PaperExecutionCapture.Snapshot(Account(run.StartedUtc,null,100m,100m,0,false),
            [],[],[],[],0,0,false);
        var fills=Fills();
        var symbol=fills[0].Symbol;
        var inputs=Enumerable.Range(0,39).Select(i=>{
            var at=Reviewed.AddMinutes(i+2);
            var price=i==0?10m:12m;
            var candle=new MarketCandlePoint(symbol,at.AddMinutes(-1),at.AddSeconds(-1),
                price,price+1m,price-1m,price,1m,price,1);
            return new PaperCaptureLineagePreflight.RawInput([candle],FormattableString.Invariant($"SYNTHETIC_QUOTE_FRAME_{i}"));
        }).ToArray();
        var hashes=inputs.Select(x=>PaperExecutionCapture.InputDigest(x.Candles,x.QuoteBody)).ToArray();
        var manifest=PaperExecutionCapture.Begin(run.RunId,run.ImplementationVersion,run.ImplementationSha256,
            VirtualRisk,run.StartedUtc,initial,hashes);
        var proofs=new List<PaperExecutionCapture.Proof>();
        PaperExecutionCapture.Frame? previous=null;
        var before=initial;
        for(var i=0;i<inputs.Length;i++)
        {
            var at=Reviewed.AddMinutes(i+2);
            var blocked=blockedLast && i==inputs.Length-1;
            var cycle=blocked?before.Account.LastCycleUtc:at;
            var cash=i==0?89.90m:101.78m;
            var equity=i==0?99.90m:101.78m;
            PaperPosition[] positions=i==0 ? [
                new PaperPosition {Id=1,Symbol=symbol,Quantity=1m,EntryPriceBrl=10m,EntryFeeBrl=.10m,
                    LastPriceBrl=10m,StopPriceBrl=9m,OpenedUtc=fills[0].ExecutedUtc,SignalClosedUtc=fills[0].SignalClosedUtc}
            ] : [];
            var monitors=before.Monitors.ToList();
            if(at>=Now.AddMinutes(-30))
                monitors.Add(new PaperMonitorSample {Id=monitors.Count+1,RecordedUtc=at,LastPaperCycleUtc=cycle,
                    Running=!blocked,RiskLocked=blocked,CashBrl=cash,EquityBrl=equity,ExposureBrl=positions.Length==0?0m:10m,
                    TotalContributionsBrl=100m,OpenPositions=positions.Length,
                    ReadyAgents=blocked?0:RacMarketSymbols.Supported.Length,BlockedAgents=blocked?RacMarketSymbols.Supported.Length:0});
            var decisions=before.Decisions.Append(new PaperDecisionAudit {Id=i+1,Symbol=symbol,CandleClosedUtc=at.AddSeconds(-1),
                RecordedUtc=at,Signal=i==0?"BUY":i==1?"SELL":"HOLD",Outcome="SYNTHETIC_DECLARATION",
                Actor="fixture",Reason="DECLARED_NOT_EXECUTED",PlacedRealOrder=false}).ToArray();
            var after=new PaperExecutionCapture.Snapshot(Account(at,cycle,cash,equity,1,blocked),
                fills.Take(i==0?1:2).ToArray(),positions,monitors,decisions,0,0,false);
            var frame=PaperExecutionCapture.Seal(manifest,previous,i,hashes[i],before,after,at);
            proofs.Add(new(frame,before,after));
            before=after;previous=frame;
        }
        return new(new(manifest.RunId,manifest.Sha256,previous!.Sha256,manifest.EvaluatorVersion,
            manifest.ImplementationSha256,manifest.RiskSha256),manifest,inputs,proofs.ToArray(),run);
    }

    private static PaperCaptureLineagePreflight.Result EvaluateVirtual(VirtualCapture fixture,
        PaperStrategyLineage.ResearchReview? review,bool missingReference=false)
    {
        var final=fixture.Proofs[^1].After;
        PaperStrategyLineage.Reference[] references=review is null ? [] : References(review,fixture.Run,final.Fills.ToArray(),final.Monitors.ToArray());
        if(missingReference) references=references.Skip(1).ToArray();
        var result=PaperCaptureLineagePreflight.Evaluate(fixture.Anchor,fixture.Manifest,fixture.Inputs,fixture.Proofs,
            Now,review,references);
        Assert.False(result.Homologated);
        Assert.False(result.OrderPlacementEnabled);
        Assert.False(result.IndependentEvidenceAuthenticated);
        Assert.False(result.AnchorAuthenticated);
        Assert.False(result.ImplementationEquivalenceProven);
        Assert.All(fixture.Proofs,p=>{
            Assert.Equal(0,p.After.OrderCount);
            Assert.Equal(0,p.After.TestnetOrderCount);
            Assert.False(p.After.TestnetEnabled);
            Assert.DoesNotContain(p.After.Decisions,d=>d.PlacedRealOrder);
        });
        return result;
    }

    [Fact]
    public void Virtual_six_months_and_complete_capture_reach_declared_review_only()
    {
        var review=VirtualReview();
        var rows=review.Records.Select(x=>x.Evidence).ToArray();
        Assert.Equal(12,rows.Length);
        // Even with every hypothetical row, an evaluation at the actual
        // pre-window date remains pending. Only explicit virtual asOf advances.
        Assert.Equal("VALIDATION_PENDING",IndependentResearchClassification.Evaluate(rows,FreezeTime,review.Window).Status);
        for(var month=1;month<=6;month++)
        {
            var cutoff=review.Window.Start.AddMonths(month);
            var virtualAsOf=new DateTimeOffset(cutoff.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero);
            var partial=rows.Where(x=>x.Month<cutoff).ToArray();
            Assert.Equal(month*2,partial.Length);
            var classification=IndependentResearchClassification.Evaluate(partial,virtualAsOf,review.Window);
            var recommendations=IndependentResearchRecommendations.Evaluate(partial,virtualAsOf,review.Window);
            Assert.Equal(month==6?"HUMAN_REVIEW_REQUIRED":"VALIDATION_PENDING",classification.Status);
            Assert.Equal(month==6,recommendations.Actions.Contains("REQUEST_ANA_HUMAN_REVIEW"));
            Assert.False(classification.TradingAuthorized);
            Assert.False(recommendations.TradingAuthorized);
        }
        // The review used below is only an in-memory declaration for the
        // lineage checker. The real approval gate denies an unauthenticated claim.
        Assert.Throws<InvalidOperationException>(()=>IndependentResearchHumanApproval.Validate(review.Approval,
            review.Approval.Reviewer,false,VirtualCohort(review),rows,Reviewed,review.Window));
        var fixture=CaptureVirtualPaper();
        var final=fixture.Proofs[^1].After;
        Assert.Equal(39,fixture.Proofs.Length);
        Assert.Equal(31,final.Monitors.Count);
        Assert.Equal(2,final.Fills.Count);
        Assert.Empty(final.Positions);
        var ledger=PaperLedgerAssessment.Evaluate(final.Fills,final.Positions);
        Assert.Equal("RECONCILED_CLOSED_TRADES",ledger.Status);
        Assert.Equal(1.78m,ledger.RealizedNetPnlBrl);
        var result=EvaluateVirtual(fixture,review);
        Assert.Equal("DECLARED_CAPTURE_AND_LINEAGE_REVIEW_REQUIRED",result.Status);
        Assert.True(result.CaptureVerified);
        Assert.Equal(39,result.Cycles);
        Assert.Equal(PaperStrategyLineage.RunDigest(review,fixture.Run),result.RunSha256);
    }

    [Fact]
    public void Virtual_rejected_missing_or_locked_controls_never_grant_homologation()
    {
        var review=VirtualReview();
        var rejected=RejectedVirtualReview(review);
        var classified=IndependentResearchClassification.Evaluate(rejected.Records.Select(x=>x.Evidence).ToArray(),
            Reviewed,review.Window);
        Assert.Equal("RESEARCH_REJECTED",classified.Status);
        Assert.Contains("INSUFFICIENT_TRADES",classified.Reasons);
        Assert.Contains("INSUFFICIENT_POSITIVE_MONTHS",classified.Reasons);
        Assert.Contains("INSUFFICIENT_PROFIT_FACTOR",classified.Reasons);
        Assert.False(classified.TradingAuthorized);
        var fixture=CaptureVirtualPaper();
        var missing=EvaluateVirtual(fixture,null);
        Assert.Equal("RESEARCH_APPROVAL_REQUIRED",missing.Status);
        Assert.Null(missing.RunSha256);
        var ineligible=EvaluateVirtual(fixture,rejected);
        Assert.Equal("REVIEW_NOT_ELIGIBLE",ineligible.Status);
        Assert.Null(ineligible.RunSha256);
        Assert.True(ineligible.CaptureVerified);
        var mismatched=EvaluateVirtual(fixture,review,missingReference:true);
        Assert.Equal("LINEAGE_INCOMPLETE_OR_MISMATCHED",mismatched.Status);
        Assert.Null(mismatched.RunSha256);
        var lockedFixture=CaptureVirtualPaper(blockedLast:true);
        var locked=EvaluateVirtual(lockedFixture,review);
        Assert.Equal("CAPTURE_CONSISTENT_RISK_BLOCKED",locked.Status);
        Assert.Null(locked.RunSha256);
        Assert.True(locked.CaptureVerified);
        Assert.True(lockedFixture.Proofs[^1].After.Account.RiskLocked);
    }
}
