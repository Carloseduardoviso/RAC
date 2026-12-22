using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Advisory snapshot of declared stress indicators and point-in-time source
/// metadata; no crisis prediction, source authentication or risk intervention.
/// </summary>
public static class RacEarlyWarningAssessment
{
    private const int MaximumRows=1000;
    public sealed record Rule(string Domain,TimeSpan MaxAge,IReadOnlyList<string> AllowedSources);
    public sealed record Observation(string Domain,string SourceId,string SourceSha256,DateTimeOffset EffectiveUtc,
        DateTimeOffset PublishedUtc,string Severity,ResearchSourceReliability.Evidence SourceEvidence);
    public sealed record AcceptedSignal(string Domain,string SourceSha256,IReadOnlyList<string> DeclaredSources,string Severity);
    public sealed record Assessment(string State,bool Complete,IReadOnlyList<string> Reasons,IReadOnlyList<string> MissingDomains,
        IReadOnlyList<string> DivergentDomains,IReadOnlyList<AcceptedSignal> Accepted,string EvidenceSha256)
    {
        public bool CrisisConfirmed=>false;
        public bool RiskChangeAuthorized=>false;
        public bool NotificationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Assessment Evaluate(IReadOnlyList<Rule> rules,IReadOnlyList<Observation> observations,DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(observations);
        if(asOf==default||rules.Count is <1 or >8||observations.Count>MaximumRows||
            rules.Any(x=>x is null||!ValidDomain(x.Domain)||x.MaxAge<=TimeSpan.Zero||x.MaxAge>TimeSpan.FromDays(366)||
                x.AllowedSources is null||x.AllowedSources.Count is <1 or >128||
                x.AllowedSources.Any(s=>!ValidId(s))||x.AllowedSources.Distinct(StringComparer.Ordinal).Count()!=x.AllowedSources.Count)||
            rules.Select(x=>x.Domain).Distinct(StringComparer.Ordinal).Count()!=rules.Count)
            throw new ArgumentException("Invalid advisory domain policy or capacity.");

        asOf=asOf.ToUniversalTime();
        var policy=rules.Select(x=>x with{AllowedSources=Array.AsReadOnly(x.AllowedSources.Order(StringComparer.Ordinal).ToArray())})
            .OrderBy(x=>x.Domain,StringComparer.Ordinal).ToDictionary(x=>x.Domain,StringComparer.Ordinal);
        var reasons=new SortedSet<string>(StringComparer.Ordinal);
        var rows=new List<Observation>();
        var valid=new List<Observation>();
        var invalid=0;
        foreach(var row in observations)
        {
            if(row is null||!ValidDomain(row.Domain)||!ValidId(row.SourceId)||!ValidDigest(row.SourceSha256)||
                row.Severity is not ("NORMAL" or "WATCH" or "ALERT")||row.SourceEvidence is null||
                row.EffectiveUtc==default||row.PublishedUtc==default)
            {reasons.Add("INVALID_OBSERVATION");invalid++;continue;}
            var item=row with{EffectiveUtc=row.EffectiveUtc.ToUniversalTime(),PublishedUtc=row.PublishedUtc.ToUniversalTime()};
            rows.Add(item);
            if(!policy.TryGetValue(item.Domain,out var rule))
            {reasons.Add("DOMAIN_NOT_DECLARED");continue;}
            if(!rule.AllowedSources.Contains(item.SourceId,StringComparer.Ordinal))
            {reasons.Add("SOURCE_NOT_ALLOWED");continue;}
            if(item.EffectiveUtc>item.PublishedUtc||item.PublishedUtc>asOf)
            {reasons.Add("INVALID_POINT_IN_TIME");continue;}
            if(asOf-item.EffectiveUtc>rule.MaxAge)
            {reasons.Add("STALE_EVIDENCE");continue;}
            if(item.SourceEvidence.Provenance!=true)
            {reasons.Add("PROVENANCE_NOT_REPORTED");continue;}
            // The shared source rubric estimates documentary quality, not
            // authentication. A current source claim is necessary but not enough.
            if(item.SourceEvidence.Current!=true||ResearchSourceReliability.Evaluate(item.SourceEvidence).Status!="REVIEW_CANDIDATE")
            {reasons.Add("SOURCE_QUALITY_INSUFFICIENT");continue;}
            valid.Add(item);
        }
        if(valid.GroupBy(x=>(x.Domain,x.SourceId)).Any(g=>g.Select(x=>x.SourceSha256).Distinct(StringComparer.Ordinal).Count()>1))
            reasons.Add("SOURCE_VERSION_AMBIGUOUS");
        var groups=valid.GroupBy(x=>(x.Domain,x.SourceSha256)).OrderBy(g=>g.Key.Domain,StringComparer.Ordinal)
            .ThenBy(g=>g.Key.SourceSha256,StringComparer.Ordinal).ToArray();
        if(groups.Any(g=>g.Select(x=>(x.EffectiveUtc,x.PublishedUtc)).Distinct().Count()>1))
            reasons.Add("SOURCE_TIMESTAMP_AMBIGUOUS");
        var accepted=groups.Select(g=>new AcceptedSignal(g.Key.Domain,g.Key.SourceSha256,
            Array.AsReadOnly(g.Select(x=>x.SourceId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()),
            g.MaxBy(x=>SeverityRank(x.Severity))!.Severity)).ToArray();
        var missing=policy.Keys.Where(d=>!valid.Any(x=>x.Domain==d)).Order(StringComparer.Ordinal).ToArray();
        if(missing.Length>0)reasons.Add("MISSING_DOMAIN_EVIDENCE");
        var divergent=valid.GroupBy(x=>x.Domain,StringComparer.Ordinal)
            .Where(g=>g.Select(x=>x.Severity).Distinct(StringComparer.Ordinal).Count()>1)
            .Select(g=>g.Key).Order(StringComparer.Ordinal).ToArray();
        if(divergent.Length>0)reasons.Add("DIVERGENT_SIGNALS");
        var complete=reasons.Count==0;
        // Never suppress a documented qualified alert merely because other
        // evidence is missing or contradictory. State is a review request only.
        var state=accepted.Any(x=>x.Severity=="ALERT")?"ALERT_REVIEW_REQUIRED":
            accepted.Any(x=>x.Severity=="WATCH")?"WATCH_REVIEW_REQUIRED":!complete?"EVIDENCE_INCOMPLETE":"REPORTED_NORMAL_ONLY";
        var canonical=rows.Distinct().OrderBy(x=>x.Domain,StringComparer.Ordinal).ThenBy(x=>x.SourceId,StringComparer.Ordinal)
            .ThenBy(x=>x.SourceSha256,StringComparer.Ordinal).ThenBy(x=>x.EffectiveUtc).ThenBy(x=>x.PublishedUtc)
            .ThenBy(x=>x.Severity,StringComparer.Ordinal).ThenBy(x=>x.SourceEvidence.Provenance)
            .ThenBy(x=>x.SourceEvidence.Current).ThenBy(x=>x.SourceEvidence.Independent).ThenBy(x=>x.SourceEvidence.Transparent)
            .ThenBy(x=>x.SourceEvidence.Reproducible).ThenBy(x=>x.SourceEvidence.ConflictDisclosed).ToArray();
        var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema="RAC_EARLY_WARNING_DECLARATION_V1",asOf,Rules=policy.Values,
            Observations=canonical,InvalidObservationCount=invalid,Reasons=reasons.ToArray()
        })));
        return new(state,complete,Array.AsReadOnly(reasons.ToArray()),Array.AsReadOnly(missing),
            Array.AsReadOnly(divergent),Array.AsReadOnly(accepted),hash);
    }

    private static int SeverityRank(string severity)=>severity=="ALERT"?2:severity=="WATCH"?1:0;
    private static bool ValidDomain(string? value)=>value is "MACRO" or "MARKET_STRESS" or "LIQUIDITY" or
        "COUNTERPARTY" or "CORPORATE_EVENTS" or "INCOME" or "REGULATION" or "CONCENTRATION";
    private static bool ValidId(string? value)=>value is {Length:>0 and <=100}&&
        value[0] is >= 'a' and <= 'z'&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool ValidDigest(string? value)=>value is {Length:64}&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
