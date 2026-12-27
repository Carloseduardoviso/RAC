using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Offline descriptive diagnostics for predeclared fictional warning cases.
/// Never issues an alert, predicts an event, authenticates independent evidence,
/// changes a threshold, ranks a model, or authorizes an action.
/// </summary>
public static class RacSyntheticWarningOutcomeAudit
{
    private const int MaxCases=1000;
    public enum BaselineKind { NeverAlert=1, AlwaysAlertAtWindowStart=2 }

    public sealed record CaseWindow(string CaseId,DateTimeOffset StartUtc,DateTimeOffset EndUtc);
    public sealed record Protocol(string StudyId,string Mode,DateTimeOffset DeclaredUtc,BaselineKind Baseline,
        IReadOnlyList<CaseWindow> Cases);
    public sealed record ProtocolReceipt(Protocol Protocol,string ProtocolSha256);
    public sealed record Observation(string CaseId,string ProtocolSha256,DateTimeOffset? AlertIssuedUtc,
        DateTimeOffset? AlertAvailableUtc,DateTimeOffset WindowClosedUtc,DateTimeOffset? OutcomeOccurredUtc,
        DateTimeOffset OutcomeAvailableUtc,string AlertEvidenceSha256,string OutcomeEvidenceSha256);
    public sealed record Metrics(int Cases,int TruePositives,int FalsePositives,int FalseNegatives,int TrueNegatives,
        int LateAlerts,decimal? FalsePositiveRate,decimal? FalseNegativeRate,decimal? MeanTimelyLeadSeconds);
    public sealed record Assessment(string Status,IReadOnlyList<string> Reasons,Metrics? Candidate,Metrics? Baseline,
        string? EvidenceSha256)
    {
        public bool ForecastAuthorized=>false;
        public bool NotificationAuthorized=>false;
        public bool ModelPromotionAuthorized=>false;
        public bool IndependentEvidenceAuthenticated=>false;
        public bool ActionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static ProtocolReceipt Seal(Protocol protocol)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        if(!FictionalId(protocol.StudyId,"synthetic-")||protocol.Mode!="SYNTHETIC_METHOD_ONLY"||
            protocol.DeclaredUtc==default||
            protocol.Baseline is not (BaselineKind.NeverAlert or BaselineKind.AlwaysAlertAtWindowStart))
            throw new ArgumentException("Invalid synthetic warning protocol.");
        var cases=Snapshot(protocol.Cases,MaxCases);
        if(cases is null||cases.Length==0||cases.Any(w=>w is null||!FictionalId(w.CaseId,"synthetic-case-")||
            w.StartUtc<=protocol.DeclaredUtc||w.EndUtc<=w.StartUtc||
            w.EndUtc-protocol.DeclaredUtc>TimeSpan.FromDays(366))||
            cases.Select(w=>w.CaseId).Distinct(StringComparer.Ordinal).Count()!=cases.Length)
            throw new ArgumentException("Invalid synthetic warning case windows.");
        var ordered=cases.Select(w=>w with
            {
                StartUtc=w.StartUtc.ToUniversalTime(),EndUtc=w.EndUtc.ToUniversalTime()
            })
            .OrderBy(w=>w.StartUtc).ThenBy(w=>w.CaseId,StringComparer.Ordinal).ToArray();
        for(int i=1;i<ordered.Length;i++)
            if(ordered[i].StartUtc<ordered[i-1].EndUtc)
                throw new ArgumentException("Overlapping synthetic warning case windows.");
        var canonical=protocol with
        {
            DeclaredUtc=protocol.DeclaredUtc.ToUniversalTime(),
            Cases=Array.AsReadOnly(ordered)
        };
        return new(canonical,Hash(new{Schema="RAC_SYNTHETIC_WARNING_PROTOCOL_V1",Protocol=canonical}));
    }

    public static Assessment Evaluate(ProtocolReceipt? receipt,IReadOnlyList<Observation>? observations,
        DateTimeOffset evaluatedUtc)
    {
        static Assessment Block(string reason)=>new("SYNTHETIC_WARNING_DIAGNOSTIC_BLOCKED",
            Array.AsReadOnly(new[]{reason}),null,null,null);

        ProtocolReceipt sealedProtocol;
        try
        {
            if(receipt is null||evaluatedUtc==default)return Block("INVALID_SYNTHETIC_PROTOCOL");
            sealedProtocol=Seal(receipt.Protocol);
            if(receipt.ProtocolSha256!=sealedProtocol.ProtocolSha256)return Block("INVALID_SYNTHETIC_PROTOCOL");
        }
        catch(ArgumentException){return Block("INVALID_SYNTHETIC_PROTOCOL");}

        evaluatedUtc=evaluatedUtc.ToUniversalTime();
        var windows=sealedProtocol.Protocol.Cases;
        var input=Snapshot(observations,MaxCases);
        if(input is null||input.Length!=windows.Count||input.Any(x=>x is null))
            return Block("CASE_COVERAGE_INVALID");
        var byId=new Dictionary<string,Observation>(StringComparer.Ordinal);
        var expectedIds=windows.Select(w=>w.CaseId).ToHashSet(StringComparer.Ordinal);
        foreach(var row in input)
            if(row.CaseId is null||!expectedIds.Contains(row.CaseId)||!byId.TryAdd(row.CaseId,row))
                return Block("CASE_COVERAGE_INVALID");

        var evidence=new HashSet<string>(StringComparer.Ordinal);
        var canonical=new List<Observation>(windows.Count);
        foreach(var w in windows)
        {
            if(!byId.TryGetValue(w.CaseId,out var row))return Block("CASE_COVERAGE_INVALID");
            if(row.ProtocolSha256!=sealedProtocol.ProtocolSha256||
                !Digest(row.AlertEvidenceSha256)||!Digest(row.OutcomeEvidenceSha256))
                return Block("INVALID_CASE_EVIDENCE");
            if(!evidence.Add(row.AlertEvidenceSha256)||!evidence.Add(row.OutcomeEvidenceSha256))
                return Block("REUSED_CASE_EVIDENCE");

            // An absent alert is a declaration backed by the completed window
            // receipt, never a fallback when an alert timestamp is unknown.
            if(row.WindowClosedUtc<w.EndUtc||row.WindowClosedUtc>evaluatedUtc||
                row.OutcomeAvailableUtc<row.WindowClosedUtc||row.OutcomeAvailableUtc>evaluatedUtc||
                row.AlertIssuedUtc.HasValue!=row.AlertAvailableUtc.HasValue||
                row.AlertIssuedUtc is { } issued&&(issued<w.StartUtc||issued>=w.EndUtc)||
                row.AlertAvailableUtc is { } available&&(available<w.StartUtc||available>=w.EndUtc||
                    available<row.AlertIssuedUtc!.Value)||
                row.OutcomeOccurredUtc is { } outcome&&(outcome<=w.StartUtc||outcome>w.EndUtc))
                return Block("CASE_CHRONOLOGY_INVALID");

            canonical.Add(row with
            {
                AlertIssuedUtc=row.AlertIssuedUtc?.ToUniversalTime(),
                AlertAvailableUtc=row.AlertAvailableUtc?.ToUniversalTime(),
                WindowClosedUtc=row.WindowClosedUtc.ToUniversalTime(),
                OutcomeOccurredUtc=row.OutcomeOccurredUtc?.ToUniversalTime(),
                OutcomeAvailableUtc=row.OutcomeAvailableUtc.ToUniversalTime()
            });
        }

        var candidate=Measure(canonical.Select(x=>(x.AlertAvailableUtc,x.OutcomeOccurredUtc)));
        // The fixed baseline shares every outcome and denominator; it is not
        // fitted to the observed results, nor a recommendation or comparison gate.
        var baseline=Measure(canonical.Select((row,i)=>(
            sealedProtocol.Protocol.Baseline==BaselineKind.AlwaysAlertAtWindowStart?
                (DateTimeOffset?)windows[i].StartUtc:null,row.OutcomeOccurredUtc)));
        var digest=Hash(new{Schema="RAC_SYNTHETIC_WARNING_OUTCOME_AUDIT_V1",
            ProtocolSha256=sealedProtocol.ProtocolSha256,EvaluatedUtc=evaluatedUtc,Observations=canonical,
            Candidate=candidate,Baseline=baseline});
        return new("SYNTHETIC_WARNING_DIAGNOSTIC_ONLY",[],candidate,baseline,digest);
    }

    private static Metrics Measure(IEnumerable<(DateTimeOffset? AlertAvailableUtc,DateTimeOffset? OutcomeOccurredUtc)> rows)
    {
        int tp=0,fp=0,fn=0,tn=0,late=0;
        decimal leadTicks=0;
        foreach(var row in rows)
        {
            if(row.OutcomeOccurredUtc is { } outcome)
            {
                if(row.AlertAvailableUtc is { } alert&&alert<outcome)
                {
                    tp++;
                    leadTicks+=(outcome-alert).Ticks;
                }
                else
                {
                    fn++;
                    if(row.AlertAvailableUtc.HasValue)late++;
                }
            }
            else if(row.AlertAvailableUtc.HasValue)fp++;
            else tn++;
        }
        return new(tp+fp+fn+tn,tp,fp,fn,tn,late,
            fp+tn==0?null:(decimal)fp/(fp+tn),
            fn+tp==0?null:(decimal)fn/(fn+tp),
            tp==0?null:leadTicks/TimeSpan.TicksPerSecond/tp);
    }

    private static T[]? Snapshot<T>(IReadOnlyList<T>? values,int max)
    {
        if(values is null)return null;
        try
        {
            int count=values.Count;
            if(count<0||count>max)return null;
            var rows=new List<T>(count);
            foreach(var value in values)
            {
                if(rows.Count==count)return null;
                rows.Add(value);
            }
            return rows.Count==count&&values.Count==count?rows.ToArray():null;
        }
        catch(InvalidOperationException){return null;}
    }

    private static bool FictionalId(string? value,string prefix)=>value is {Length:<=80}&&
        value.Length>prefix.Length&&value.StartsWith(prefix,StringComparison.Ordinal)&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    private static bool Digest(string? value)=>value is {Length:64}&&value.Any(c=>c!='0')&&
        value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
