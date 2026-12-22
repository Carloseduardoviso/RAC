using System.Security.Cryptography;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

/// <summary>
/// Read-only consistency check of a declared, single-strategy virtual run.
/// Digests alone cannot authenticate review, archive origin, implementation equivalence,
/// or capture-time custody. Legacy account-wide records must not be retroactively tagged.
/// </summary>
public static class PaperStrategyLineage
{
    public sealed record ResearchReview(ResearchExperimentPlan.Row Stress,string HistoricalManifestId,
        DateTimeOffset StressFrozenUtc,DateTimeOffset NormalFrozenUtc,IndependentResearchWindow Window,
        string SelectedFreezeId,IReadOnlyList<IndependentResearchArchiveEvidence.Record> Records,
        IndependentResearchHumanApproval.Evidence Approval);
    public sealed record Run(Guid RunId,string ImplementationVersion,string ImplementationSha256,DateTimeOffset StartedUtc);
    public sealed record Reference(string RunSha256,string Kind,long Id,string ContentSha256);
    public sealed record Result(string Status,int ReconciledTrades,string? RunSha256)
    {
        public bool Homologated=>false;
        public bool OrderPlacementEnabled=>false;
        public bool IndependentEvidenceAuthenticated=>false;
    }

    // Identifies declarations; neither this digest nor Bind establishes their truth.
    public static string RunDigest(ResearchReview research,Run run)=>Hash(new {
        Schema="RAC_DECLARED_PAPER_LINEAGE_V1",run.RunId,run.ImplementationVersion,run.ImplementationSha256,
        StartedUtc=run.StartedUtc.ToUniversalTime(),research.HistoricalManifestId,
        Window=research.Window.Version,Engine=ResearchEngineCatalog.Current.Id,research.SelectedFreezeId,
        research.Approval.ApprovalId,research.Approval.CohortDigest,reviewer=research.Approval.Reviewer,
        IssuedUtc=research.Approval.IssuedUtc.ToUniversalTime()});

    public static Reference Bind(string run,PaperFill row)=>new(run,"FILL",row.Id,Hash(new {
        row.Id,row.Symbol,row.Side,row.Reason,row.Quantity,row.PriceBrl,row.FeeBrl,row.RealizedPnlBrl,
        ExecutedUtc=row.ExecutedUtc.ToUniversalTime(),SignalClosedUtc=row.SignalClosedUtc.ToUniversalTime()}));
    public static Reference Bind(string run,PaperPosition row)=>new(run,"POSITION",row.Id,Hash(new {
        row.Id,row.Symbol,row.Quantity,row.EntryPriceBrl,row.StopPriceBrl,row.EntryFeeBrl,row.LastPriceBrl,
        OpenedUtc=row.OpenedUtc.ToUniversalTime(),SignalClosedUtc=row.SignalClosedUtc.ToUniversalTime()}));
    public static Reference Bind(string run,PaperMonitorSample row)=>new(run,"MONITOR",row.Id,Hash(new {
        row.Id,row.EquityBrl,row.CashBrl,row.ExposureBrl,row.TotalContributionsBrl,row.DrawdownPercent,
        row.ReadyAgents,row.BlockedAgents,row.OpenPositions,row.Running,row.RiskLocked,
        RecordedUtc=row.RecordedUtc.ToUniversalTime(),LastPaperCycleUtc=row.LastPaperCycleUtc?.ToUniversalTime()}));

    public static Result Evaluate(ResearchReview? research,Run? run,IReadOnlyList<PaperFill>? fills,
        IReadOnlyList<PaperPosition>? positions,IReadOnlyList<PaperMonitorSample>? samples,
        IReadOnlyList<Reference>? references,DateTimeOffset now)
    {
        static Result Block(string reason)=>new(reason,0,null);
        if(research is null || !ReviewMatches(research,now))return Block("REVIEW_NOT_ELIGIBLE");
        if(run is null || run.RunId==Guid.Empty || string.IsNullOrWhiteSpace(run.ImplementationVersion) ||
            run.ImplementationVersion.Length>128 || run.ImplementationVersion.Any(char.IsControl) ||
            !Sha256(run.ImplementationSha256) || run.StartedUtc<research.Approval.IssuedUtc ||
            run.StartedUtc>now-PaperStage04Readiness.ObservationWindow)
            return Block("PAPER_RUN_INVALID");
        if(fills is null || positions is null || samples is null || references is null ||
            fills.Count>PaperLedgerAssessment.MaxFills || positions.Count>RacMarketSymbols.Supported.Length ||
            samples.Count>PaperStage04Readiness.MaxObservationSamples ||
            references.Count!=fills.Count+positions.Count+samples.Count ||
            fills.Any(x=>x is null) || positions.Any(x=>x is null) || samples.Any(x=>x is null) ||
            references.Any(x=>x is null))
            return Block("LINEAGE_INCOMPLETE_OR_MISMATCHED");
        if(fills.Any(f=>f.Symbol!=research.Stress.Symbol || f.ExecutedUtc<run.StartedUtc ||
                f.ExecutedUtc>now || f.SignalClosedUtc>f.ExecutedUtc || f.SignalClosedUtc==default) ||
            positions.Any(p=>p.Symbol!=research.Stress.Symbol || p.OpenedUtc<run.StartedUtc || p.OpenedUtc>now ||
                p.SignalClosedUtc>p.OpenedUtc || p.SignalClosedUtc==default) ||
            samples.Any(s=>s.RecordedUtc<run.StartedUtc || s.RecordedUtc>now ||
                (s.LastPaperCycleUtc is { } cycle && cycle<run.StartedUtc)))
            return Block("PAPER_EVIDENCE_OUTSIDE_RUN");

        var digest=RunDigest(research,run);
        var expected=fills.Select(f=>Bind(digest,f)).Concat(positions.Select(p=>Bind(digest,p)))
            .Concat(samples.Select(s=>Bind(digest,s))).ToArray();
        if(expected.Any(x=>x.Id<=0) || expected.Select(x=>(x.Kind,x.Id)).Distinct().Count()!=expected.Length ||
            references.Select(x=>(x.Kind,x.Id)).Distinct().Count()!=references.Count ||
            !expected.ToHashSet().SetEquals(references))
            return Block("LINEAGE_INCOMPLETE_OR_MISMATCHED");

        var ledger=PaperLedgerAssessment.Evaluate(fills,positions);
        var diagnostic=PaperStage04Readiness.Evaluate(ledger,samples,now);
        if(ledger.Status!="RECONCILED_CLOSED_TRADES" || ledger.RealizedNetPnlBrl is not >0m ||
            diagnostic.ObservationStatus!="OBSERVED_LOCAL_CONTINUITY")
            return Block("PAPER_EVIDENCE_INSUFFICIENT");

        return new("DECLARED_LINEAGE_MATCHED_REVIEW_REQUIRED",ledger.ClosedTrades,digest);
    }

    private static bool ReviewMatches(ResearchReview r,DateTimeOffset now)
    {
        if(r.Window!=IndependentResearchWindow.V1 && r.Window!=IndependentResearchWindow.V2 ||
            r.Approval is null || r.Stress is null || r.Stress.Parameters is null ||
            r.Stress.Parameters.SlippagePctPerSide!=.20m || !Sha256(r.HistoricalManifestId) ||
            r.Approval.ApprovalId==Guid.Empty || string.IsNullOrWhiteSpace(r.Approval.Reviewer) ||
            r.Approval.Reviewer.Length>128 || r.Approval.Reviewer.Any(char.IsControl) ||
            r.Approval.IssuedUtc>now || !r.Window.IsComplete(r.Approval.IssuedUtc) ||
            r.Records is null || r.Records.Count!=12 || r.Records.Any(x=>x is null || x.Evidence is null))
            return false;
        try
        {
            var baseRow=r.Stress with {Parameters=r.Stress.Parameters with {SlippagePctPerSide=.05m}};
            var engine=ResearchEngineCatalog.Current.Id;
            var stressFreeze=IndependentResearchFreeze.Create(r.Stress,engine,r.HistoricalManifestId,r.StressFrozenUtc,r.Window);
            var baseFreeze=IndependentResearchFreeze.Create(baseRow,engine,r.HistoricalManifestId,r.NormalFrozenUtc,r.Window);
            if(r.SelectedFreezeId!=stressFreeze && r.SelectedFreezeId!=baseFreeze)return false;
            if(r.Records.Select(x=>x.Digest).Distinct(StringComparer.Ordinal).Count()!=12 ||
                r.Records.Select(x=>x.ExecutionId).Distinct(StringComparer.Ordinal).Count()!=12)return false;
            foreach(var record in r.Records)
            {
                if(record.FreezeId==stressFreeze)
                {
                    if(!IndependentResearchArchiveEvidence.Verify(record,r.Stress,r.HistoricalManifestId,r.StressFrozenUtc,r.Window))return false;
                }
                else if(record.FreezeId==baseFreeze)
                {
                    if(!IndependentResearchArchiveEvidence.Verify(record,baseRow,r.HistoricalManifestId,r.NormalFrozenUtc,r.Window))return false;
                }
                else return false;
            }
            // Same cohort canonicalization used by IndependentResearchReviewReader.
            var cohort=Hash(new {ManifestId=r.HistoricalManifestId,
                FreezeIds=new[]{stressFreeze,baseFreeze}.OrderBy(x=>x,StringComparer.Ordinal).ToArray(),
                EvidenceDigests=r.Records.Select(x=>x.Digest).OrderBy(x=>x,StringComparer.Ordinal).ToArray()});
            var rows=r.Records.Select(x=>x.Evidence).ToArray();
            return IndependentResearchHumanApproval.Digest(cohort,rows)==r.Approval.CohortDigest &&
                IndependentResearchRecommendations.Evaluate(rows,r.Approval.IssuedUtc,r.Window)
                    .Actions.Contains("REQUEST_ANA_HUMAN_REVIEW");
        }
        catch(ArgumentException){return false;}
        catch(OverflowException){return false;}
    }

    private static bool Sha256(string? value)=>value is { Length:64 } &&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash(object value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
