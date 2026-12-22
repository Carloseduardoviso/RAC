using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Synthetic diagnostic replay metadata. Availability is asserted by the fixture,
// not independently authenticated historical knowledge.
public sealed record RacDiagnosticReplayObservation(Guid Id,string SourceId,DateTimeOffset AvailableUtc,
    RacSafetyDiagnostics.Snapshot Snapshot);
public sealed record RacDiagnosticReplayEnvelope(RacDiagnosticReplayObservation Observation,string EnvelopeSha256);
public sealed record RacDiagnosticReplayResult(string Status,string SourceId,DateTimeOffset DecisionUtc,
    Guid? ObservationId,string? ObservationSha256,string? DiagnosticStatus,IReadOnlyList<string> IncidentCodes,string ReplaySha256)
{
    public bool HistoricalDecisionAuthenticated=>false;
    public bool OriginVerified=>false;
    public bool RiskChangeAuthorized=>false;
    public bool RuntimeActionAuthorized=>false;
    public bool TradingAuthorized=>false;
}

public static class RacOperationalDecisionReplay
{
    private const int MaxObservations=10000;

    public static RacDiagnosticReplayEnvelope Seal(RacDiagnosticReplayObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var sample=observation.Snapshot;
        if(observation.Id==Guid.Empty||!ValidId(observation.SourceId)||sample is null||
            sample.ObservedUtc==default||observation.AvailableUtc<sample.ObservedUtc||
            sample.TestnetOrderCount<0||sample.OpenPaperAlerts<0||sample.PendingPolicyReviews<0||
            InvalidSampleTime(sample.LastPaperCycleUtc,sample.ObservedUtc)||
            InvalidSampleTime(sample.LastMonitorSampleUtc,sample.ObservedUtc))
            throw new ArgumentException("Invalid synthetic diagnostic observation.",nameof(observation));

        var canonical=observation with {
            AvailableUtc=observation.AvailableUtc.ToUniversalTime(),
            Snapshot=sample with {
                ObservedUtc=sample.ObservedUtc.ToUniversalTime(),
                LastPaperCycleUtc=sample.LastPaperCycleUtc?.ToUniversalTime(),
                LastMonitorSampleUtc=sample.LastMonitorSampleUtc?.ToUniversalTime()
            }
        };
        return new(canonical,Hash(new {Schema="RAC_DIAGNOSTIC_OBSERVATION_V1",Observation=canonical}));
    }

    public static RacDiagnosticReplayResult Replay(string sourceId,DateTimeOffset decisionUtc,TimeSpan maxObservationAge,
        IReadOnlyList<RacDiagnosticReplayEnvelope> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);
        if(!ValidId(sourceId)||decisionUtc==default||maxObservationAge<=TimeSpan.Zero||
            maxObservationAge>TimeSpan.FromDays(1)||observations.Count>MaxObservations)
            throw new ArgumentException("Invalid synthetic diagnostic replay boundary.");

        decisionUtc=decisionUtc.ToUniversalTime();
        var candidates=new List<RacDiagnosticReplayEnvelope>();
        bool invalid=false;
        foreach(var envelope in observations)
        {
            if(envelope?.Observation is null){invalid=true;continue;}
            // A foreign source or future availability must not affect the replay output.
            if(envelope.Observation.SourceId!=sourceId||envelope.Observation.AvailableUtc>decisionUtc)continue;
            RacDiagnosticReplayEnvelope canonical;
            try{canonical=Seal(envelope.Observation);}
            catch(ArgumentException){invalid=true;continue;}
            if(canonical.EnvelopeSha256!=envelope.EnvelopeSha256){invalid=true;continue;}
            candidates.Add(canonical);
        }
        var hashes=candidates.Select(x=>x.EnvelopeSha256).Distinct(StringComparer.Ordinal)
            .OrderBy(x=>x,StringComparer.Ordinal).ToArray();

        RacDiagnosticReplayResult Finish(string status,RacDiagnosticReplayEnvelope? selected=null,string? diagnostic=null,
            string[]? incidents=null)
        {
            incidents??=[];
            var digest=Hash(new {Schema="RAC_SYNTHETIC_DIAGNOSTIC_REPLAY_V1",SourceId=sourceId,DecisionUtc=decisionUtc,
                MaxAgeTicks=maxObservationAge.Ticks,KnownEvidenceSha256=hashes,Status=status,
                ObservationId=selected?.Observation.Id,ObservationSha256=selected?.EnvelopeSha256,
                DiagnosticStatus=diagnostic,IncidentCodes=incidents});
            return new(status,sourceId,decisionUtc,selected?.Observation.Id,selected?.EnvelopeSha256,
                diagnostic,Array.AsReadOnly(incidents),digest);
        }

        if(invalid)return Finish("INVALID_HISTORICAL_EVIDENCE");
        if(candidates.Count==0)return Finish("NO_HISTORICAL_OBSERVATION");
        var distinct=new List<RacDiagnosticReplayEnvelope>();
        foreach(var group in candidates.GroupBy(x=>x.Observation.Id))
        {
            if(group.Select(x=>x.EnvelopeSha256).Distinct(StringComparer.Ordinal).Count()!=1)
                return Finish("CONFLICTING_HISTORICAL_IDENTITY");
            distinct.Add(group.First());
        }
        var latest=distinct.Max(x=>x.Observation.Snapshot.ObservedUtc);
        var matching=distinct.Where(x=>x.Observation.Snapshot.ObservedUtc==latest).ToArray();
        if(matching.Length!=1)return Finish("AMBIGUOUS_HISTORICAL_OBSERVATION");
        var selected=matching[0];
        if(decisionUtc-latest>maxObservationAge)return Finish("STALE_HISTORICAL_OBSERVATION",selected);

        // Only the evaluation clock advances; the original evidence digest remains unchanged.
        // Current policy semantics, not a claim that this revision was actually used in history.
        var report=RacSafetyDiagnostics.Evaluate(selected.Observation.Snapshot with {ObservedUtc=decisionUtc});
        return Finish("REPLAYED_SYNTHETIC_DIAGNOSTIC",selected,report.Status,
            report.Incidents.Select(x=>x.Code).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
    }

    private static bool InvalidSampleTime(DateTimeOffset? value,DateTimeOffset observed)
        =>value.HasValue&&(value.Value==default||value.Value>observed);
    private static bool ValidId(string? value)=>value is {Length:>0 and <=80}&&char.IsAsciiLetterOrDigit(value[0])&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
