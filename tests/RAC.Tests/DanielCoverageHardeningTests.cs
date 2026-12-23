using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class DanielCoverageHardeningTests
{
    private static readonly DateTimeOffset T = DateTimeOffset.FromUnixTimeMilliseconds(1800000000000);

    [Theory]
    [InlineData("0", "101.1")]
    [InlineData("101.2", "101.1")]
    [InlineData("101", "0")]
    public void StructurallyInvalidQuotesAreRejectedNotCountedAsCoverage(string bid, string ask)
    {
        var info = JsonSerializer.Serialize(new { symbols = new[]{
            new { symbol="BADUSDT", status="TRADING", quoteAsset="USDT", isSpotTradingAllowed=true },
            new { symbol="LOWUSDT", status="TRADING", quoteAsset="USDT", isSpotTradingAllowed=true } } });
        object Ticker(string symbol, string volume, string buy, string sell) => new {
            symbol, lowPrice="100", highPrice="103", quoteVolume=volume,
            bidPrice=buy, askPrice=sell, closeTime=T.ToUnixTimeMilliseconds()
        };
        var tickers = JsonSerializer.Serialize(new[] {
            Ticker("BADUSDT", "2000000", bid, ask),
            Ticker("LOWUSDT", "1", "101", "101.1") });
        var coverage = DanielBinanceMarketParser.ParseCoverage(info, tickers, T);
        var low = Assert.Single(coverage.Observations);
        Assert.Equal("LOWUSDT", low.Symbol);
        Assert.Equal("LOW_QUOTE_VOLUME", DanielMarketDiscovery.Evaluate(low,T).Reason);
        Assert.Equal(2, coverage.ExpectedMarkets);
        Assert.Empty(coverage.MissingTickers);
        Assert.Equal("BADUSDT", Assert.Single(coverage.RejectedTickers));
        Assert.Equal("MISSING_OR_INVALID_FIELD", coverage.RejectionReasons["BADUSDT"]);
        Assert.False(coverage.TradingAuthorized);
    }

    [Theory]
    [InlineData("INVALID_DATA")]
    [InlineData("STALE_OR_FUTURE_DATA")]
    [InlineData("UNSUPPORTED_MARKET")]
    public void PreviouslyStoredInvalidDecisionCannotQualifyCompleteCoverage(string reason)
    {
        var good = new DanielMarketObservation("GOODUSDT", true, 2_000_000m, 100m, 100.1m, 3m, T);
        var bad = reason switch
        {
            "INVALID_DATA" => good with { Symbol="BADUSDT", Bid=0m },
            "STALE_OR_FUTURE_DATA" => good with { Symbol="BADUSDT", ObservedUtc=T.AddMinutes(-2).AddTicks(-1) },
            _ => good with { Symbol="BADUSD" }
        };
        var snapshot = DanielResearchSnapshot.Create(new[] { good, bad }, T);
        Assert.Equal(reason, snapshot.Decisions.Single(d => d.Observation.Symbol==bad.Symbol).Reason);
        var json = JsonSerializer.Serialize(new { Schema="DANIEL_COVERAGE_V1", Snapshot=snapshot,
            ExpectedMarkets=2, MissingTickers=Array.Empty<string>(), RejectedTickers=Array.Empty<string>(),
            RejectionReasons=Array.Empty<KeyValuePair<string,string>>(), TradingAuthorized=false });
        Assert.Throws<FormatException>(()=>DanielResearchEvidence.Classify(json,1));
    }

    [Theory]
    [InlineData("42")]
    [InlineData("{}")]
    [InlineData("{\"Reason\":\"UNKNOWN\"}")]
    [InlineData("{\"Reason\":null}")]
    [InlineData("{\"Reason\":\"INVALID_DATA\",\"Reason\":\"RESEARCH_ONLY\"}")]
    public void CoverageWithMalformedAcceptedDecisionFailsClosed(string decision)
    {
        var json = "{\"Schema\":\"DANIEL_COVERAGE_V1\",\"ExpectedMarkets\":1,\"Snapshot\":{\"Decisions\":["+
            decision+"]},\"MissingTickers\":[],\"RejectedTickers\":[]}";
        Assert.Throws<FormatException>(()=>DanielResearchEvidence.Classify(json,1));
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task PersistenceRechecksObservationBoundaryAndPreservesPartition()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_DANIEL_COVERAGE_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using (var db=new RacDbContext(options)) await db.Database.MigrateAsync();
            var factory=new Factory(options);
            var tasks=new RacAgentTaskStore(factory);
            var store=new DanielDiscoveryStore(factory);
            var now=DateTimeOffset.UtcNow;
            var good=new DanielMarketObservation("GOODUSDT",true,2_000_000m,100m,100.1m,3m,now.AddMinutes(-2));
            var rows=new[] {
                good,
                good with {Symbol="BADBIDUSDT",Bid=0m},
                good with {Symbol="CROSSEDUSDT",Ask=99m},
                good with {Symbol="STALEUSDT",ObservedUtc=now.AddMinutes(-2).AddTicks(-1)},
                good with {Symbol="FUTUREUSDT",ObservedUtc=now.AddTicks(1)},
                good with {Symbol="LOWUSDT",QuoteVolume24h=1m}
            };
            var coverage=new DanielMarketCoverage(rows,["MISSINGUSDT"],["PRIORUSDT"],8) {
                RejectionReasons=new Dictionary<string,string> {["PRIORUSDT"]="INVALID_PRICE_RANGE"}
            };
            var task=await tasks.EnqueueAsync("rebeca","daniel","MARKET_DISCOVERY",default);
            var lease=(await tasks.ClaimAsync("daniel",default))!.LeaseId!.Value;
            Assert.True(await store.SaveAsync(task.Id,lease,rows,now,default,coverage));
            Assert.False(await store.SaveAsync(task.Id,lease,rows,now,default,coverage));
            var saved=Assert.Single(await store.ReadRecentAsync(10,default));
            Assert.Equal(1,saved.CandidateCount);
            using (var doc=JsonDocument.Parse(saved.ResearchSnapshotJson!))
            {
                var root=doc.RootElement;
                Assert.Equal(8,root.GetProperty("ExpectedMarkets").GetInt32());
                var decisions=root.GetProperty("Snapshot").GetProperty("Decisions").EnumerateArray().ToArray();
                Assert.Equal(new[]{"GOODUSDT","LOWUSDT"},decisions.Select(d=>d.GetProperty("Observation").GetProperty("Symbol").GetString()).ToArray());
                Assert.All(decisions,d=>Assert.Equal(now.AddMinutes(-2),d.GetProperty("Observation").GetProperty("ObservedUtc").GetDateTimeOffset()));
                Assert.Equal("MISSINGUSDT",Assert.Single(root.GetProperty("MissingTickers").EnumerateArray()).GetString());
                Assert.Equal(new[]{"BADBIDUSDT","CROSSEDUSDT","FUTUREUSDT","PRIORUSDT","STALEUSDT"},
                    root.GetProperty("RejectedTickers").EnumerateArray().Select(x=>x.GetString()).ToArray());
                var reasons=root.GetProperty("RejectionReasons").EnumerateArray().ToDictionary(
                    x=>x.GetProperty("Key").GetString()!,x=>x.GetProperty("Value").GetString());
                Assert.Equal("MISSING_OR_INVALID_FIELD",reasons["BADBIDUSDT"]);
                Assert.Equal("MISSING_OR_INVALID_FIELD",reasons["CROSSEDUSDT"]);
                Assert.Equal("STALE_OR_FUTURE_DATA",reasons["FUTUREUSDT"]);
                Assert.Equal("STALE_OR_FUTURE_DATA",reasons["STALEUSDT"]);
                Assert.Equal("INVALID_PRICE_RANGE",reasons["PRIORUSDT"]);
                Assert.False(root.GetProperty("TradingAuthorized").GetBoolean());
            }
            Assert.Equal("PARTIAL_COVERAGE",DanielResearchEvidence.Classify(saved.ResearchSnapshotJson,saved.CandidateCount));
            await tasks.FinishAsync(task.Id,"daniel",lease,true,default);
            var next=await tasks.EnqueueAsync("rebeca","daniel","MARKET_DISCOVERY",default);
            var nextLease=(await tasks.ClaimAsync("daniel",default))!.LeaseId!.Value;
            var unsupported=new[]{good with {Symbol="BADUSD"}};
            await Assert.ThrowsAsync<ArgumentException>(()=>store.SaveAsync(next.Id,nextLease,unsupported,now,default,
                new DanielMarketCoverage(unsupported,[],[],1)));
            var onlyInvalid=new[]{good with {Symbol="ZEROUSDT",Bid=0m}};
            Assert.True(await store.SaveAsync(next.Id,nextLease,onlyInvalid,now,default,
                new DanielMarketCoverage(onlyInvalid,[],[],1)));
            var second=(await store.ReadRecentAsync(10,default)).Single(x=>x.TaskId==next.Id);
            Assert.Equal(0,second.CandidateCount);
            Assert.Equal("NO_VALID_OBSERVATIONS",DanielResearchEvidence.Classify(second.ResearchSnapshotJson,0));
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
