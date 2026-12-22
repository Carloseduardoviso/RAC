using RAC.Api.Services;
using RAC.Domain;

namespace RAC.Tests;

public sealed class BrokerPublicFeedStatusAssessmentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static MarketQuote[] Quotes(DateTimeOffset? observed = null) => RacMarketSymbols.Supported.Select(symbol =>
        new MarketQuote { Symbol = symbol, PriceUsdt = 1m, Source = RacMarketSymbols.Source, ObservedUtc = observed ?? Now.AddSeconds(-10) }).ToArray();
    private static MarketFeedHealth Health(string state = "LIVE", DateTimeOffset? success = null, string source = RacMarketSymbols.Source) =>
        new(state, source, Now.AddSeconds(-10), success ?? Now.AddSeconds(-10), null, null);

    [Fact]
    public void CompleteRecentCacheRequiresMatchingCollectorEvidence()
    {
        var status = BrokerPublicFeedStatusAssessment.Evaluate(Quotes(), Health(), Now);
        Assert.Equal("FRESH_CACHE", status.Status);
        Assert.Equal(12, status.QuoteCount);
        Assert.Equal(12, status.ExpectedQuoteCount);
        Assert.Equal(Now.AddSeconds(-10), status.ObservedUtc);
        Assert.False(status.PrivateConnectionVerified);
        Assert.False(status.TradingAuthorized);
        Assert.Equal("COLLECTOR_UNCONFIRMED", BrokerPublicFeedStatusAssessment.Evaluate(Quotes(), null, Now).Status);
        Assert.Equal("COLLECTOR_UNCONFIRMED", BrokerPublicFeedStatusAssessment.Evaluate(Quotes(), Health("WAITING"), Now).Status);
        Assert.Equal("COLLECTOR_UNCONFIRMED", BrokerPublicFeedStatusAssessment.Evaluate(Quotes(), Health(success:Now.AddSeconds(-9)), Now).Status);
    }

    [Fact]
    public void EmptyIncompleteStaleAndDegradedAreNeverHealthy()
    {
        Assert.Equal("NO_CACHED_DATA", BrokerPublicFeedStatusAssessment.Evaluate([], Health(), Now).Status);
        Assert.Equal("INCOMPLETE_CACHE", BrokerPublicFeedStatusAssessment.Evaluate(Quotes().Skip(1).ToArray(), Health(), Now).Status);
        Assert.Equal("STALE_CACHE", BrokerPublicFeedStatusAssessment.Evaluate(Quotes(Now.AddMinutes(-3).AddTicks(-1)), Health(), Now).Status);
        Assert.Equal("COLLECTOR_DEGRADED", BrokerPublicFeedStatusAssessment.Evaluate(Quotes(),
            Health("DEGRADED") with { Error = "synthetic-sensitive-error-marker" }, Now).Status);
        Assert.Equal("COLLECTOR_UNCONFIRMED", BrokerPublicFeedStatusAssessment.Evaluate(Quotes(), Health(source:"other"), Now).Status);
    }

    [Fact]
    public void CorruptMixedFutureAndDuplicateRowsAreInvalid()
    {
        var quotes = Quotes();
        quotes[0].Source = "other";
        Assert.Equal("INVALID_CACHE", BrokerPublicFeedStatusAssessment.Evaluate(quotes, Health(), Now).Status);
        quotes = Quotes();
        quotes[0].PriceUsdt = 0;
        Assert.Equal("INVALID_CACHE", BrokerPublicFeedStatusAssessment.Evaluate(quotes, Health(), Now).Status);
        quotes = Quotes();
        quotes[0].ObservedUtc = Now.AddSeconds(-11);
        Assert.Equal("INVALID_CACHE", BrokerPublicFeedStatusAssessment.Evaluate(quotes, Health(), Now).Status);
        Assert.Equal("INVALID_CACHE", BrokerPublicFeedStatusAssessment.Evaluate(Quotes(Now.AddTicks(1)), Health(), Now).Status);
        quotes = Quotes();
        quotes[1].Symbol = quotes[0].Symbol;
        Assert.Equal("INVALID_CACHE", BrokerPublicFeedStatusAssessment.Evaluate(quotes, Health(), Now).Status);
    }
}
