using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Bounded declared synthetic context for research preflight. No source retrieval, model invocation, recommendation or financial action.</summary>
public static class RacSyntheticMarketContext
{
    private const string OnChain = "ON_CHAIN_ACTIVITY", Sentiment = "SENTIMENT_SCORE", Macro = "MACRO_SERIES";
    public sealed record Source(string SourceId,string PublisherGroup,string Kind);
    public sealed record Observation(string EventId,string SourceId,string ContentSha256,
        DateTimeOffset ObservedUtc,DateTimeOffset AvailableUtc,decimal Value,decimal Uncertainty,
        string? ModelSha256,ResearchSourceReliability.Evidence Reliability);
    public sealed record Request(string Mode,DateTimeOffset AsOfUtc,int MaximumAgeMinutes,int MaximumMacroAgeDays,
        IReadOnlyList<Source> Sources,string ApprovedDeclaredModelSha256,
        IReadOnlyList<RacMacroVintageSnapshot.Requirement> MacroRequirements,
        IReadOnlyList<RacMacroVintageSnapshot.Vintage> MacroVintages);
    public sealed record Result(string Status,decimal? OnChainActivity,decimal? SentimentMean,
        decimal? MaximumSentimentUncertainty,string? MacroEvidenceSha256,IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool TradingAuthorized => false;
        public bool RecommendationProvided => false;
        public bool SourceAuthenticated => false;
        public bool ModelInferenceVerified => false;
        public bool RiskChangeAuthorized => false;
    }

    public static Result Evaluate(Request request,IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(observations);
        if(request.Mode!="SYNTHETIC_ONLY" || request.AsOfUtc==default ||
            request.MaximumAgeMinutes is <1 or >1440 || request.MaximumMacroAgeDays is <1 or >366 ||
            request.Sources is null || request.Sources.Count is <3 or >64 ||
            !Digest(request.ApprovedDeclaredModelSha256) || observations.Count>2048 ||
            request.MacroRequirements is null || request.MacroVintages is null)
            throw new ArgumentException("Invalid synthetic context boundary.");
        var asOf=request.AsOfUtc.ToUniversalTime();
        var sources=request.Sources.ToArray();
        if(sources.Any(s=>s is null || !RacTreasuryPlanning.ValidId(s.SourceId) ||
            !RacTreasuryPlanning.ValidId(s.PublisherGroup) || s.Kind is not (OnChain or Sentiment or Macro)) ||
            sources.Select(s=>s.SourceId).Distinct(StringComparer.Ordinal).Count()!=sources.Length)
            throw new ArgumentException("Invalid or duplicate source declaration.");
        var bySource=sources.ToDictionary(s=>s.SourceId,StringComparer.Ordinal);
        if(request.MacroRequirements.Any(r=>r?.Series is null ||
            !bySource.TryGetValue(r.Series.SourceId,out var source) || source.Kind!=Macro))
            throw new ArgumentException("Macro series outside declared source scope.");

        var macro=RacMacroVintageSnapshot.Build(request.MacroRequirements,request.MacroVintages,asOf);
        var findings=new SortedSet<string>(StringComparer.Ordinal);
        if(!macro.Complete)findings.Add("MACRO_INCOMPLETE");
        else if(macro.Values.GroupBy(v=>v.Series.Id,StringComparer.Ordinal)
            .Any(g=>IsMacroStale(g.MaxBy(v=>v.PeriodStart)!,asOf,request.MaximumMacroAgeDays)))
            findings.Add("MACRO_STALE");

        var valid=new List<Observation>();
        foreach(var row in observations)
        {
            if(row is null){findings.Add("INVALID_EVIDENCE");continue;}
            // Ignore evidence unavailable when the research declaration was made.
            if(row.AvailableUtc>asOf)continue;
            if(!RacTreasuryPlanning.ValidId(row.SourceId) || !bySource.TryGetValue(row.SourceId,out var source)
                || source.Kind==Macro){findings.Add("UNAUTHORIZED_SOURCE");continue;}
            if(!RacTreasuryPlanning.ValidId(row.EventId) || !Digest(row.ContentSha256) ||
                row.ObservedUtc==default || row.AvailableUtc<row.ObservedUtc || row.ObservedUtc>asOf ||
                row.Reliability is null)
            {findings.Add("INVALID_EVIDENCE");continue;}
            if(asOf-row.ObservedUtc>TimeSpan.FromMinutes(request.MaximumAgeMinutes))
            {findings.Add("STALE_EVIDENCE");continue;}
            if(ResearchSourceReliability.Evaluate(row.Reliability).Status!="REVIEW_CANDIDATE" ||
                row.Reliability.Independent!=true || row.Reliability.Current!=true)
            {findings.Add("SOURCE_REVIEW_REQUIRED");continue;}
            if(source.Kind==OnChain && (row.Value<0m || row.Value>1_000_000_000_000m ||
                row.Uncertainty!=0m || row.ModelSha256 is not null))
            {findings.Add("INVALID_ON_CHAIN_DECLARATION");continue;}
            if(source.Kind==Sentiment)
            {
                if(row.ModelSha256!=request.ApprovedDeclaredModelSha256)
                {findings.Add("INVALID_MODEL_DECLARATION");continue;}
                if(row.Value is <-1m or >1m || row.Uncertainty is <0m or >1m)
                {findings.Add("INVALID_SENTIMENT_DECLARATION");continue;}
                if(row.Uncertainty>.25m)
                {findings.Add("SENTIMENT_UNCERTAIN");continue;}
            }
            valid.Add(row with { ObservedUtc=row.ObservedUtc.ToUniversalTime(),
                AvailableUtc=row.AvailableUtc.ToUniversalTime() });
        }
        var known=valid.Distinct().OrderBy(r=>r.EventId,StringComparer.Ordinal)
            .ThenBy(r=>r.SourceId,StringComparer.Ordinal).ThenBy(r=>r.ContentSha256,StringComparer.Ordinal)
            .ThenBy(r=>r.ObservedUtc).ThenBy(r=>r.AvailableUtc).ThenBy(r=>r.Value).ThenBy(r=>r.Uncertainty)
            .ThenBy(r=>r.ModelSha256,StringComparer.Ordinal)
            .ThenBy(r=>r.Reliability.Provenance).ThenBy(r=>r.Reliability.Current)
            .ThenBy(r=>r.Reliability.Independent).ThenBy(r=>r.Reliability.Transparent)
            .ThenBy(r=>r.Reliability.Reproducible).ThenBy(r=>r.Reliability.ConflictDisclosed).ToArray();
        if(known.GroupBy(r=>r.EventId,StringComparer.Ordinal).Any(g=>g.Count()!=1))
            findings.Add("CONFLICTING_EVENT");
        var onChain=known.Where(r=>bySource[r.SourceId].Kind==OnChain).ToArray();
        var sentiment=known.Where(r=>bySource[r.SourceId].Kind==Sentiment).ToArray();
        if(onChain.Length!=1)findings.Add("ON_CHAIN_CONTEXT_NOT_UNIQUE");
        if(sentiment.Length<2)findings.Add("SENTIMENT_INSUFFICIENT");
        if(sentiment.GroupBy(r=>r.ContentSha256,StringComparer.Ordinal).Any(g=>g.Count()!=1))
            findings.Add("SENTIMENT_REPOST_CONFLICT");
        var groups=sentiment.GroupBy(r=>bySource[r.SourceId].PublisherGroup,StringComparer.Ordinal).ToArray();
        if(groups.Length<2 || groups.Any(g=>g.Count()*2>sentiment.Length))
            findings.Add("SENTIMENT_PUBLISHER_CONCENTRATION");
        if(sentiment.Length>=2 && sentiment.Max(r=>r.Value)-sentiment.Min(r=>r.Value)>1m)
            findings.Add("SENTIMENT_DIVERGENCE");

        var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
            Schema="RAC_SYNTHETIC_MARKET_CONTEXT_V1",AsOfUtc=asOf,
            request.MaximumAgeMinutes,request.MaximumMacroAgeDays,request.ApprovedDeclaredModelSha256,
            Sources=sources.OrderBy(s=>s.SourceId,StringComparer.Ordinal),
            Macro=macro.EvidenceSha256,
            Evidence=known.Select(r=>new {r.EventId,r.SourceId,r.ContentSha256,r.ObservedUtc,r.AvailableUtc,
                Value=r.Value.ToString("G29",CultureInfo.InvariantCulture),
                Uncertainty=r.Uncertainty.ToString("G29",CultureInfo.InvariantCulture),r.ModelSha256,r.Reliability}),
            Findings=findings.ToArray()
        })));
        if(findings.Count!=0)
            return new("SYNTHETIC_CONTEXT_ABSTAIN",null,null,null,null,Array.AsReadOnly(findings.ToArray()),hash);
        return new("DECLARED_CONTEXT_ONLY",onChain[0].Value,sentiment.Average(r=>r.Value),
            sentiment.Max(r=>r.Uncertainty),macro.EvidenceSha256,Array.Empty<string>(),hash);
    }
    private static bool IsMacroStale(RacMacroVintageSnapshot.Vintage value,DateTimeOffset asOf,int maximumAgeDays)
    {
        var periodEnd=value.PeriodStart.AddMonths(value.Series.Frequency=="MONTHLY"?1:3);
        var closedUtc=new DateTimeOffset(periodEnd.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero);
        var maximumAge=TimeSpan.FromDays(maximumAgeDays);
        return asOf-value.AvailableUtc>maximumAge || asOf-closedUtc>maximumAge;
    }
    private static bool Digest(string? value)=>value is {Length:64} &&
        value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
}
