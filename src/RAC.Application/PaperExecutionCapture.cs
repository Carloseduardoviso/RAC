using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

/// <summary>
/// In-memory contract for a predeclared isolated PAPER execution capture. It does
/// not start a worker, create a ledger, prove source custody, authorize an order,
/// or identify a qualified research candidate. Persisting trusted capture-time
/// evidence and implementation equivalence requires a separately audited design.
/// </summary>
public static class PaperExecutionCapture
{
    private const int MaxCycles=120;
    private const int MaxDecisions=20000;
    public sealed record Snapshot(PaperAccount Account,IReadOnlyList<PaperFill> Fills,
        IReadOnlyList<PaperPosition> Positions,IReadOnlyList<PaperMonitorSample> Monitors,
        IReadOnlyList<PaperDecisionAudit> Decisions,int OrderCount,int TestnetOrderCount,bool TestnetEnabled);
    public sealed record Manifest(Guid RunId,string EvaluatorVersion,string ImplementationSha256,string RiskSha256,
        DateTimeOffset StartedUtc,string InitialSnapshotSha256,IReadOnlyList<string> InputSha256,string Sha256);
    public sealed record Frame(string ManifestSha256,int Sequence,string InputSha256,string PreviousSha256,
        string BeforeSha256,string AfterSha256,DateTimeOffset ObservedUtc,bool RiskLocked,bool Running,string Sha256);
    public sealed record Proof(Frame Frame,Snapshot Before,Snapshot After);
    public sealed record Assessment(string Status,int Cycles)
    {
        public bool Homologated=>false;
        public bool IndependentEvidenceAuthenticated=>false;
        public bool OrderPlacementEnabled=>false;
    }

    public static string InputDigest(IReadOnlyList<MarketCandlePoint> candles,string quoteBody)
    {
        ArgumentNullException.ThrowIfNull(candles);
        ArgumentNullException.ThrowIfNull(quoteBody);
        if(candles.Count>3000 || Encoding.UTF8.GetByteCount(quoteBody)>2_000_000 ||
            candles.Any(x=>x is null) || candles.Select(x=>(x.Symbol,x.OpenUtc)).Distinct().Count()!=candles.Count)
            throw new ArgumentException("Invalid or oversized input capture.");
        return Hash(new {Schema="RAC_DECLARED_PAPER_INPUT_V1",Candles=candles.OrderBy(x=>x.Symbol,StringComparer.Ordinal)
            .ThenBy(x=>x.OpenUtc).ToArray(),QuoteSha256=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(quoteBody)))});
    }

    public static Manifest Begin(Guid runId,string evaluatorVersion,string implementationSha256,string riskSha256,
        DateTimeOffset startedUtc,Snapshot initial,IReadOnlyList<string> inputSha256)
    {
        if(runId==Guid.Empty || !Version(evaluatorVersion) || !Digest(implementationSha256) || !Digest(riskSha256) ||
            startedUtc==default || inputSha256 is null || inputSha256.Count is <1 or >MaxCycles || inputSha256.Any(x=>!Digest(x)))
            throw new ArgumentException("Invalid capture manifest.");
        RequireSafeSnapshot(initial);
        if(!initial.Account.Running || initial.Account.RiskLocked || initial.Fills.Count!=0 || initial.Positions.Count!=0 ||
            initial.Monitors.Count!=0 || initial.Decisions.Count!=0 || initial.Account.LastCycleUtc is not null)
            throw new InvalidOperationException("Capture must start with a new, running and unlocked isolated ledger.");
        var declaration=new Manifest(runId,evaluatorVersion,implementationSha256,riskSha256,startedUtc.ToUniversalTime(),
            SnapshotDigest(initial),Array.AsReadOnly(inputSha256.ToArray()),"");
        return declaration with {Sha256=ManifestDigest(declaration)};
    }

    public static Frame Seal(Manifest manifest,Frame? previous,int sequence,string inputSha256,
        Snapshot before,Snapshot after,DateTimeOffset observedUtc)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if(!Digest(manifest.Sha256) || manifest.Sha256!=ManifestDigest(manifest) ||
            manifest.InputSha256.Count is <1 or >MaxCycles || sequence<0 || sequence>=manifest.InputSha256.Count ||
            inputSha256!=manifest.InputSha256[sequence] || observedUtc<manifest.StartedUtc)
            throw new InvalidOperationException("Capture sequence or manifest does not match.");
        RequireSafeSnapshot(before);RequireSafeSnapshot(after);
        if(!before.Account.Running || before.Account.RiskLocked || (after.Account.RiskLocked && after.Account.Running))
            throw new InvalidOperationException("Capture cannot continue from a stopped/locked account or hide a risk lock.");
        var beforeSha=SnapshotDigest(before);
        if(sequence==0)
        {
            if(previous is not null || beforeSha!=manifest.InitialSnapshotSha256)
                throw new InvalidOperationException("Initial snapshot does not match.");
        }
        else if(previous is null || previous.ManifestSha256!=manifest.Sha256 || previous.Sequence!=sequence-1 ||
            previous.Sha256!=FrameDigest(previous) || previous.AfterSha256!=beforeSha || previous.RiskLocked || !previous.Running ||
            observedUtc<previous.ObservedUtc)
            throw new InvalidOperationException("Previous capture does not match.");
        var earliest=previous?.ObservedUtc??manifest.StartedUtc;
        if(after.Account.UpdatedUtc<earliest || after.Account.UpdatedUtc>observedUtc ||
            (after.Account.Running && !after.Account.RiskLocked &&
             (after.Account.LastCycleUtc is not { } cycle || cycle<earliest || cycle>observedUtc ||
              (before.Account.LastCycleUtc is { } priorCycle && cycle<=priorCycle))))
            throw new InvalidOperationException("No new persisted PAPER cycle or valid blocked transition.");
        if(!AppendOnly(before.Fills,after.Fills,x=>x.Id,x=>x.ExecutedUtc,earliest,observedUtc) ||
            !AppendOnly(before.Monitors,after.Monitors,x=>x.Id,x=>x.RecordedUtc,earliest,observedUtc) ||
            !AppendOnly(before.Decisions,after.Decisions,x=>x.Id,x=>x.RecordedUtc,earliest,observedUtc))
            throw new InvalidOperationException("Capture history was removed, changed or retrodated.");
        var frame=new Frame(manifest.Sha256,sequence,inputSha256,previous?.Sha256??manifest.Sha256,
            beforeSha,SnapshotDigest(after),observedUtc.ToUniversalTime(),after.Account.RiskLocked,after.Account.Running,"");
        return frame with {Sha256=FrameDigest(frame)};
    }

    public static Assessment Verify(Manifest manifest,string evaluatorVersion,string implementationSha256,string riskSha256,
        IReadOnlyList<string> observedInputSha256,IReadOnlyList<Proof> proofs)
    {
        static Assessment Block()=>new("CAPTURE_INCONSISTENT",0);
        if(manifest is null || observedInputSha256 is null || proofs is null || proofs.Count is <1 or >MaxCycles ||
            evaluatorVersion!=manifest.EvaluatorVersion || implementationSha256!=manifest.ImplementationSha256 ||
            riskSha256!=manifest.RiskSha256 || manifest.InputSha256 is null || proofs.Any(x=>x is null || x.Frame is null || x.Before is null || x.After is null) ||
            !observedInputSha256.SequenceEqual(manifest.InputSha256,StringComparer.Ordinal) || proofs.Count!=manifest.InputSha256.Count)
            return Block();
        try
        {
            var declared=Begin(manifest.RunId,evaluatorVersion,implementationSha256,riskSha256,
                manifest.StartedUtc,proofs[0].Before,observedInputSha256);
            if(declared.Sha256!=manifest.Sha256 || declared.InitialSnapshotSha256!=manifest.InitialSnapshotSha256)
                return Block();
            Frame? previous=null;
            for(var i=0;i<proofs.Count;i++)
            {
                var p=proofs[i];
                var expected=Seal(manifest,previous,i,observedInputSha256[i],p.Before,p.After,p.Frame.ObservedUtc);
                if(expected!=p.Frame)return Block();
                previous=p.Frame;
            }
            return new(previous!.RiskLocked||!previous.Running?"CAPTURE_CONSISTENT_RISK_BLOCKED":
                "CAPTURE_CONSISTENT_REVIEW_REQUIRED",proofs.Count);
        }
        catch(ArgumentException){return Block();}
        catch(InvalidOperationException){return Block();}

    }

    private static void RequireSafeSnapshot(Snapshot? s)
    {
        if(s is null || s.Account is null || s.Account.Id!=1 || s.OrderCount!=0 || s.TestnetOrderCount!=0 || s.TestnetEnabled ||
            s.Fills is null || s.Positions is null || s.Monitors is null || s.Decisions is null ||
            s.Fills.Count>PaperLedgerAssessment.MaxFills || s.Positions.Count>RacMarketSymbols.Supported.Length ||
            s.Monitors.Count>PaperStage04Readiness.MaxObservationSamples || s.Decisions.Count>MaxDecisions ||
            !Unique(s.Fills,x=>x.Id)||!Unique(s.Positions,x=>x.Id)||!Unique(s.Monitors,x=>x.Id)||!Unique(s.Decisions,x=>x.Id) ||
            s.Decisions.Any(x=>x.PlacedRealOrder))
            throw new InvalidOperationException("Capture is incomplete, oversized, or non-PAPER.");
    }
    private static bool Unique<T>(IReadOnlyList<T> items,Func<T,long> id) where T:class=>
        items.All(x=>x is not null && id(x)>0) && items.Select(id).Distinct().Count()==items.Count;
    private static bool AppendOnly<T>(IReadOnlyList<T> before,IReadOnlyList<T> after,Func<T,long> id,
        Func<T,DateTimeOffset> timestamp,DateTimeOffset earliest,DateTimeOffset latest) where T:class
    {
        var old=before.ToDictionary(id,Hash);
        var current=after.ToDictionary(id);
        if(old.Any(x=>!current.TryGetValue(x.Key,out var value)||x.Value!=Hash(value)))return false;
        return after.Where(x=>!old.ContainsKey(id(x))).All(x=>timestamp(x)>=earliest&&timestamp(x)<=latest);
    }
    private static string SnapshotDigest(Snapshot s)=>Hash(new {Schema="RAC_DECLARED_PAPER_SNAPSHOT_V1",
        s.Account,Fills=s.Fills.OrderBy(x=>x.Id).ToArray(),Positions=s.Positions.OrderBy(x=>x.Id).ToArray(),
        Monitors=s.Monitors.OrderBy(x=>x.Id).ToArray(),Decisions=s.Decisions.OrderBy(x=>x.Id).ToArray(),
        s.OrderCount,s.TestnetOrderCount,s.TestnetEnabled});
    private static string ManifestDigest(Manifest m)=>Hash(new {Schema="RAC_DECLARED_PAPER_MANIFEST_V1",m.RunId,m.EvaluatorVersion,
        m.ImplementationSha256,m.RiskSha256,StartedUtc=m.StartedUtc.ToUniversalTime(),m.InitialSnapshotSha256,m.InputSha256});
    private static string FrameDigest(Frame f)=>Hash(new {Schema="RAC_DECLARED_PAPER_FRAME_V1",f.ManifestSha256,f.Sequence,
        f.InputSha256,f.PreviousSha256,f.BeforeSha256,f.AfterSha256,ObservedUtc=f.ObservedUtc.ToUniversalTime(),f.RiskLocked,f.Running});
    private static bool Digest(string? value)=>value is {Length:64} && value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static bool Version(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=128&&!value.Any(char.IsControl);
    private static string Hash(object value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
