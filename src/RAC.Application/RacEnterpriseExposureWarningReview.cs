using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Local documentary linkage from explicitly declared, scoped enterprise exposure
/// metadata to exact accepted warning references. A link is not an impact,
/// causal estimate, forecast, source authentication, or operational alert.
/// </summary>
public static class RacEnterpriseExposureWarningReview
{
    private const int MaxExposures=1000;
    private const int MaxRules=8;
    private const int MaxSources=128;
    private const int MaxObservations=1000;

    public sealed record Exposure(string EntityId,string ExposureId,string Domain,string EvidenceSha256,
        DateTimeOffset ObservedUtc,DateTimeOffset AvailableUtc,DateTimeOffset ExpiresUtc,string WarningSourceSha256);
    public sealed record Link(string EntityId,string ExposureId,string Domain,string ExposureEvidenceSha256,
        string WarningSourceSha256,string DeclaredWarningSeverity);
    public sealed record Assessment(string Status,string WarningState,bool WarningComplete,string? WarningEvidenceSha256,
        IReadOnlyList<string> Reasons,IReadOnlyList<Link> Links,string? ReviewEvidenceSha256)
    {
        public bool SourceAuthenticated=>false;
        public bool CausalEffectEstablished=>false;
        public bool ForecastGenerated=>false;
        public bool RecommendationProvided=>false;
        public bool NotificationAuthorized=>false;
        public bool RiskChangeAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Assessment Evaluate(string entityId,DateTimeOffset asOf,TimeSpan maxExposureAge,
        string expectedWarningEvidenceSha256,IReadOnlyList<Exposure>? exposures,
        IReadOnlyList<RacEarlyWarningAssessment.Rule>? rules,
        IReadOnlyList<RacEarlyWarningAssessment.Observation>? observations)
    {
        if(!ValidId(entityId)||!entityId.StartsWith("fictional-",StringComparison.Ordinal)||
            entityId.Length<="fictional-".Length||asOf==default||maxExposureAge<=TimeSpan.Zero||
            maxExposureAge>TimeSpan.FromDays(366)||!ValidDigest(expectedWarningEvidenceSha256))
            throw new ArgumentException("Invalid declared exposure review boundary.");
        asOf=asOf.ToUniversalTime();
        static Assessment Block(string reason,RacEarlyWarningAssessment.Assessment? warning=null)
            =>new("EXPOSURE_WARNING_REVIEW_BLOCKED",warning?.State??"EVIDENCE_INCOMPLETE",
                warning?.Complete??false,warning?.EvidenceSha256,Array.AsReadOnly(new[]{reason}),[],null);

        // Recompute the existing documentary warning from defensive snapshots;
        // never accept an externally supplied assessment as evidence.
        var ruleRows=Snapshot(rules,MaxRules);
        var observationRows=Snapshot(observations,MaxObservations);
        if(ruleRows is null||observationRows is null)return Block("WARNING_EVIDENCE_INCOMPLETE");
        var ruleCopies=new List<RacEarlyWarningAssessment.Rule>(ruleRows.Length);
        foreach(var rule in ruleRows)
        {
            if(rule is null)return Block("WARNING_EVIDENCE_INCOMPLETE");
            var sources=Snapshot(rule.AllowedSources,MaxSources);
            if(sources is null)return Block("WARNING_EVIDENCE_INCOMPLETE");
            ruleCopies.Add(rule with {AllowedSources=Array.AsReadOnly(sources)});
        }
        RacEarlyWarningAssessment.Assessment warning;
        try
        {
            warning=RacEarlyWarningAssessment.Evaluate(ruleCopies,observationRows,asOf);
        }
        catch(ArgumentException){return Block("WARNING_EVIDENCE_INCOMPLETE");}
        if(warning.EvidenceSha256!=expectedWarningEvidenceSha256)
            return Block("WARNING_EVIDENCE_MISMATCH");
        // Preserve a matched warning's state, including a declared alert with
        // incomplete/divergent evidence, but do not produce a linkage projection.
        if(!warning.Complete)return Block("WARNING_EVIDENCE_INCOMPLETE",warning);

        var input=Snapshot(exposures,MaxExposures);
        if(input is null||input.Length==0)return Block("EXPOSURE_EVIDENCE_MISSING_OR_INVALID",warning);
        var canonical=new List<Exposure>(input.Length);
        foreach(var row in input)
        {
            // Foreign or malformed metadata never enters a report or diagnostic digest.
            if(row is null||row.EntityId!=entityId||!ValidId(row.ExposureId)||!ValidDomain(row.Domain)||
                !ValidDigest(row.EvidenceSha256)||!ValidDigest(row.WarningSourceSha256)||
                row.ObservedUtc==default||row.AvailableUtc==default||row.ExpiresUtc==default||
                row.ObservedUtc>row.AvailableUtc||row.AvailableUtc>asOf||row.ExpiresUtc<=asOf||
                asOf-row.ObservedUtc>maxExposureAge)
                return Block("EXPOSURE_EVIDENCE_MISSING_OR_INVALID",warning);
            canonical.Add(row with
            {
                ObservedUtc=row.ObservedUtc.ToUniversalTime(),
                AvailableUtc=row.AvailableUtc.ToUniversalTime(),
                ExpiresUtc=row.ExpiresUtc.ToUniversalTime()
            });
        }
        var distinct=canonical.Distinct().OrderBy(x=>x.ExposureId,StringComparer.Ordinal).ToArray();
        if(distinct.GroupBy(x=>x.ExposureId,StringComparer.Ordinal).Any(g=>g.Count()!=1))
            return Block("CONFLICTING_EXPOSURE_ID",warning);

        var accepted=warning.Accepted.ToDictionary(x=>(x.Domain,x.SourceSha256));
        var links=new List<Link>(distinct.Length);
        foreach(var row in distinct)
        {
            if(!accepted.TryGetValue((row.Domain,row.WarningSourceSha256),out var signal))
                return Block("DECLARED_WARNING_LINK_NOT_FOUND",warning);
            links.Add(new(row.EntityId,row.ExposureId,row.Domain,row.EvidenceSha256,
                signal.SourceSha256,signal.Severity));
        }

        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_DECLARED_ENTERPRISE_EXPOSURE_WARNING_V1",EntityId=entityId,AsOfUtc=asOf,
            MaxExposureAgeTicks=maxExposureAge.Ticks,WarningEvidenceSha256=warning.EvidenceSha256,
            Exposures=distinct,Links=links
        })));
        return new("DECLARED_EXPOSURE_REVIEW_ONLY",warning.State,true,warning.EvidenceSha256,
            [],Array.AsReadOnly(links.ToArray()),digest);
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
            return rows.Count==count&&values.Count==count ? rows.ToArray() : null;
        }
        catch(InvalidOperationException){return null;}
    }

    private static bool ValidDomain(string? value)=>value is "MACRO" or "MARKET_STRESS" or "LIQUIDITY" or
        "COUNTERPARTY" or "CORPORATE_EVENTS" or "INCOME" or "REGULATION" or "CONCENTRATION";
    private static bool ValidId(string? value)=>value is {Length:>0 and <=100}&&
        value[0] is >= 'a' and <= 'z'&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool ValidDigest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
