using RAC.Domain;

namespace RAC.Api.Services;

/// <summary>Diagnostic summary of already-cached public reference data, never a connection test.</summary>
public sealed record BrokerPublicFeedStatusAssessment(string Status,int? QuoteCount,int ExpectedQuoteCount,DateTimeOffset? ObservedUtc)
{
    public bool PrivateConnectionVerified=>false;
    public bool TradingAuthorized=>false;
    public const string DiagnosticScope="CACHED_PUBLIC_REFERENCE_ONLY";

    public static BrokerPublicFeedStatusAssessment NotEnabled()=>new("NOT_ENABLED",null,RacMarketSymbols.Supported.Length,null);

    public static BrokerPublicFeedStatusAssessment Evaluate(IReadOnlyList<MarketQuote> quotes,MarketFeedHealth? health,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        var expected=RacMarketSymbols.Supported.Length;
        BrokerPublicFeedStatusAssessment Result(string status,DateTimeOffset? observed=null) =>
            new(status,quotes.Count,expected,observed);
        if(quotes.Count==0)return Result("NO_CACHED_DATA");
        if(quotes.Count>expected||quotes.Any(q=>q is null||q.Source!=RacMarketSymbols.Source||
            !RacMarketSymbols.IsSupported(q.Symbol)||q.PriceUsdt<=0||q.ObservedUtc==default||q.ObservedUtc>now)||
            quotes.Select(q=>q.Symbol).Distinct(StringComparer.Ordinal).Count()!=quotes.Count)
            return Result("INVALID_CACHE");
        var observed=quotes[0].ObservedUtc;
        if(quotes.Any(q=>q.ObservedUtc!=observed))return Result("INVALID_CACHE");
        if(quotes.Count!=expected)return Result("INCOMPLETE_CACHE");
        if(now-observed>TimeSpan.FromMinutes(3))return Result("STALE_CACHE",observed);
        if(health is null||health.Source!=RacMarketSymbols.Source||health.LastSuccessUtc!=observed)
            return Result("COLLECTOR_UNCONFIRMED",observed);
        if(health.Status=="DEGRADED"||health.Error is not null)return Result("COLLECTOR_DEGRADED",observed);
        return Result(health.Status=="LIVE"?"FRESH_CACHE":"COLLECTOR_UNCONFIRMED",observed);
    }
}
