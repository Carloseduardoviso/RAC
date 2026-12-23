using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;
using RAC.Domain;

namespace RAC.Tests;

public sealed partial class PaperStrategyLineageTests
{
    private static readonly DateTimeOffset FreezeTime=new(2026,12,22,0,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset Reviewed=new(2027,7,1,0,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset Now=Reviewed.AddMinutes(40);
    private static readonly string Manifest=new('A',64), Source=new('B',64), Implementation=new('C',64);

    private static string Hash(object value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    private static PaperStrategyLineage.ResearchReview Review()
    {
        var window=IndependentResearchWindow.V2;
        var stress=ResearchExperimentPlan.Build(["BTCUSDT"]).First(x=>x.Parameters.SlippagePctPerSide==.20m);
        var normal=stress with {Parameters=stress.Parameters with {SlippagePctPerSide=.05m}};
        var engine=ResearchEngineCatalog.Current.Id;
        string Freeze(ResearchExperimentPlan.Row row)=>IndependentResearchFreeze.Create(row,engine,Manifest,FreezeTime,window);
        var ids=new[]{Freeze(stress),Freeze(normal)};
        var records=new[]{stress,normal}.SelectMany(row=>Enumerable.Range(0,6).Select(i=>{
            var evidence=new IndependentResearchGate.Evidence(window.Start.AddMonths(i),
                (row.Parameters.FeePctPerSide+row.Parameters.SlippagePctPerSide)/100,6,30m,10m,1m,false);
            var freeze=Freeze(row);
            var execution=IndependentResearchArchiveEvidence.ExecutionIdentity(row,Source,evidence.Month,freeze,window);
            return new IndependentResearchArchiveEvidence.Record(execution,freeze,Source,evidence,IndependentResearchArchiveEvidence.Digest(execution,freeze,evidence));
        })).ToArray();
        var cohort=Hash(new {ManifestId=Manifest,FreezeIds=ids.OrderBy(x=>x,StringComparer.Ordinal).ToArray(),
            EvidenceDigests=records.Select(x=>x.Digest).OrderBy(x=>x,StringComparer.Ordinal).ToArray()});
        var approval=new IndependentResearchHumanApproval.Evidence(Guid.NewGuid(),"synthetic-reviewer",
            IndependentResearchHumanApproval.Digest(cohort,records.Select(x=>x.Evidence).ToArray()),Reviewed);
        return new(stress,Manifest,FreezeTime,FreezeTime,window,ids[0],records,approval);
    }

    private static PaperStrategyLineage.Run Run()=>new(Guid.NewGuid(),"synthetic-paper-version",Implementation,Reviewed.AddMinutes(1));
    private static PaperFill[] Fills()=>[
        new(){ Id=1, Symbol="BTCUSDT",Side="BUY",Reason="synthetic",Quantity=1,PriceBrl=10,FeeBrl=.10m,ExecutedUtc=Reviewed.AddMinutes(2),SignalClosedUtc=Reviewed.AddMinutes(1)},
        new(){ Id=2, Symbol="BTCUSDT",Side="SELL",Reason="synthetic",Quantity=1,PriceBrl=12,FeeBrl=.12m,RealizedPnlBrl=1.78m,ExecutedUtc=Reviewed.AddMinutes(3),SignalClosedUtc=Reviewed.AddMinutes(2)}
    ];
    private static PaperMonitorSample[] Samples()=>Enumerable.Range(0,31).Select(i=>{
        var utc=Now.AddMinutes(i-30);
        return new PaperMonitorSample {Id=i+1,RecordedUtc=utc,LastPaperCycleUtc=utc.AddSeconds(-20),
            Running=true,EquityBrl=100,CashBrl=100,ReadyAgents=RacMarketSymbols.Supported.Length};
    }).ToArray();
    private static PaperStrategyLineage.Reference[] References(PaperStrategyLineage.ResearchReview research,PaperStrategyLineage.Run run,PaperFill[] fills,PaperMonitorSample[] samples)
    {
        var digest=PaperStrategyLineage.RunDigest(research,run);
        return fills.Select(x=>PaperStrategyLineage.Bind(digest,x)).Concat(samples.Select(x=>PaperStrategyLineage.Bind(digest,x))).ToArray();
    }

    [Fact]
    public void Binds_declared_records_to_exact_review_without_granting_homologation()
    {
        var review=Review();var run=Run();var fills=Fills();var samples=Samples();
        var result=PaperStrategyLineage.Evaluate(review,run,fills,[],samples,References(review,run,fills,samples),Now);
        Assert.Equal("DECLARED_LINEAGE_MATCHED_REVIEW_REQUIRED",result.Status);
        Assert.Equal(1,result.ReconciledTrades);
        Assert.False(result.Homologated);
        Assert.False(result.OrderPlacementEnabled);
        Assert.False(result.IndependentEvidenceAuthenticated);
    }

    [Fact]
    public void V2_future_window_and_retrospective_approval_cannot_create_qualified_lineage()
    {
        var review=Review(); var run=Run();var fills=Fills();var samples=Samples();
        var refs=References(review,run,fills,samples);
        Assert.Equal("REVIEW_NOT_ELIGIBLE",PaperStrategyLineage.Evaluate(review,run,fills,[],samples,refs,FreezeTime).Status);
        var premature=review with {Approval=review.Approval with {IssuedUtc=Reviewed.AddDays(-1)}};
        Assert.Equal("REVIEW_NOT_ELIGIBLE",PaperStrategyLineage.Evaluate(premature,run,fills,[],samples,refs,Now).Status);
    }

    [Fact]
    public void Different_candidate_or_review_digest_cannot_reuse_evidence()
    {
        var review=Review();var run=Run();var fills=Fills();var samples=Samples();
        var refs=References(review,run,fills,samples);
        var wrong=review with {SelectedFreezeId=new string('D',64)};
        Assert.Equal("REVIEW_NOT_ELIGIBLE",PaperStrategyLineage.Evaluate(wrong,run,fills,[],samples,refs,Now).Status);
        wrong=review with {Approval=review.Approval with {CohortDigest=new string('E',64)}};
        Assert.Equal("REVIEW_NOT_ELIGIBLE",PaperStrategyLineage.Evaluate(wrong,run,fills,[],samples,refs,Now).Status);
        var otherVersion=run with {ImplementationVersion="other-version"};
        Assert.Equal("LINEAGE_INCOMPLETE_OR_MISMATCHED",PaperStrategyLineage.Evaluate(review,otherVersion,fills,[],samples,refs,Now).Status);
    }

    [Fact]
    public void Missing_duplicate_or_modified_records_and_pre_review_fills_are_blocked()
    {
        var review=Review();var run=Run();var fills=Fills();var samples=Samples();
        var refs=References(review,run,fills,samples);
        Assert.Equal("LINEAGE_INCOMPLETE_OR_MISMATCHED",PaperStrategyLineage.Evaluate(review,run,fills,[],samples,refs.Skip(1).ToArray(),Now).Status);
        Assert.Equal("LINEAGE_INCOMPLETE_OR_MISMATCHED",PaperStrategyLineage.Evaluate(review,run,fills,[],samples,refs.Append(refs[0]).ToArray(),Now).Status);
        samples[10].CashBrl=101;
        Assert.Equal("LINEAGE_INCOMPLETE_OR_MISMATCHED",PaperStrategyLineage.Evaluate(review,run,fills,[],samples,refs,Now).Status);
        fills[0].ExecutedUtc=Reviewed.AddMinutes(-1);
        Assert.Equal("PAPER_EVIDENCE_OUTSIDE_RUN",PaperStrategyLineage.Evaluate(review,run,fills,[],samples,References(review,run,fills,samples),Now).Status);
    }

    [Fact]
    public void No_positive_candidate_ledger_or_discontinuous_monitoring_never_pass()
    {
        var review=Review();var run=Run();var fills=Fills();var samples=Samples();
        fills[1].PriceBrl=9;fills[1].RealizedPnlBrl=-1.22m;
        Assert.Equal("PAPER_EVIDENCE_INSUFFICIENT",PaperStrategyLineage.Evaluate(review,run,fills,[],samples,References(review,run,fills,samples),Now).Status);
        fills=Fills();samples[12].RiskLocked=true;
        Assert.Equal("PAPER_EVIDENCE_INSUFFICIENT",PaperStrategyLineage.Evaluate(review,run,fills,[],samples,References(review,run,fills,samples),Now).Status);
        fills[0].Symbol="ETHUSDT";fills[1].Symbol="ETHUSDT";
        Assert.Equal("PAPER_EVIDENCE_OUTSIDE_RUN",PaperStrategyLineage.Evaluate(review,run,fills,[],samples,References(review,run,fills,samples),Now).Status);
    }

    [Fact]
    public void Three_trades_per_cost_and_recomputed_hashes_do_not_bypass_research_gate()
    {
        var review=Review();var run=Run();var fills=Fills();var samples=Samples();
        var rejected=review.Records.Select(row=>{
            var first=row.Evidence.Month==review.Window.Start;
            var evidence=row.Evidence with {Trades=first?3:0,Profit=first?30m:0m,Loss=first?10m:0m};
            return row with {Evidence=evidence,Digest=IndependentResearchArchiveEvidence.Digest(row.ExecutionId,row.FreezeId,evidence)};
        }).ToArray();
        var cohort=Hash(new {ManifestId=Manifest,FreezeIds=rejected.Select(x=>x.FreezeId).Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray(),
            EvidenceDigests=rejected.Select(x=>x.Digest).OrderBy(x=>x,StringComparer.Ordinal).ToArray()});
        review=review with {Records=rejected,Approval=review.Approval with {
            CohortDigest=IndependentResearchHumanApproval.Digest(cohort,rejected.Select(x=>x.Evidence).ToArray())}};
        Assert.Equal("REVIEW_NOT_ELIGIBLE",PaperStrategyLineage.Evaluate(review,run,fills,[],samples,
            References(review,run,fills,samples),Now).Status);
    }

    [Fact]
    public void Open_position_requires_its_own_matching_reference()
    {
        var review=Review();var run=Run();var samples=Samples();
        var buy=new PaperFill {Id=3,Symbol="BTCUSDT",Side="BUY",Reason="synthetic",PriceBrl=10,FeeBrl=.10m,Quantity=1,
            ExecutedUtc=Reviewed.AddMinutes(4),SignalClosedUtc=Reviewed.AddMinutes(3)};
        var fills=Fills().Append(buy).ToArray();
        var position=new PaperPosition {Id=1,Symbol=buy.Symbol,Quantity=1,EntryPriceBrl=10,EntryFeeBrl=.10m,
            LastPriceBrl=11,StopPriceBrl=9,OpenedUtc=buy.ExecutedUtc,SignalClosedUtc=buy.SignalClosedUtc};
        var refs=References(review,run,fills,samples);
        Assert.Equal("LINEAGE_INCOMPLETE_OR_MISMATCHED",PaperStrategyLineage.Evaluate(review,run,fills,[position],samples,refs,Now).Status);
        refs=refs.Append(PaperStrategyLineage.Bind(PaperStrategyLineage.RunDigest(review,run),position)).ToArray();
        Assert.Equal("DECLARED_LINEAGE_MATCHED_REVIEW_REQUIRED",PaperStrategyLineage.Evaluate(review,run,fills,[position],samples,refs,Now).Status);
        position.StopPriceBrl=8;
        Assert.Equal("LINEAGE_INCOMPLETE_OR_MISMATCHED",PaperStrategyLineage.Evaluate(review,run,fills,[position],samples,refs,Now).Status);
    }
}
