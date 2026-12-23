using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class DanielFreshnessMetricsTests
{
    private const string Duration = "rac.daniel.ticker.duration";
    private const string Ages = "rac.daniel.market.timestamp_age";
    private sealed record Measurement(string Name,double Value,KeyValuePair<string,object?>[] Tags);

    private sealed class Capture : IDisposable
    {
        private readonly MeterListener listener = new();
        private readonly ConcurrentQueue<Measurement> measurements = new();
        private int calls;
        public int Calls => calls;
        public Capture(bool throwOnMeasurement=false)
        {
            listener.InstrumentPublished=(i,l)=>
            {
                if(i.Meter.Name=="RAC.DanielMarketCoverage")
                    l.EnableMeasurementEvents(i);
            };
            void Record(Instrument i,double value,ReadOnlySpan<KeyValuePair<string,object?>> tags)
            {
                Interlocked.Increment(ref calls);
                measurements.Enqueue(new(i.Name,value,tags.ToArray()));
                if(throwOnMeasurement) throw new InvalidOperationException("Fixture listener failed.");
            }
            listener.SetMeasurementEventCallback<long>((i,v,t,_)=>Record(i,v,t));
            listener.SetMeasurementEventCallback<double>((i,v,t,_)=>Record(i,v,t));
            listener.Start();
        }
        public Measurement[] Read()=>measurements.ToArray();
        public void Dispose()=>listener.Dispose();
    }

    private sealed class Handler(bool failInfo=false,bool failTicker=false,bool duplicateTicker=false) : HttpMessageHandler
    {
        private static readonly (string Symbol,int AgeSeconds)[] Markets={
            ("PRIVATE_FUTUREUSDT",-60),("PRIVATE_FRESH_A_USDT",10),
            ("PRIVATE_FRESH_B_USDT",45),("PRIVATE_FRESH_C_USDT",75),("PRIVATE_FRESH_D_USDT",105),
            ("PRIVATE_STALE_A_USDT",180),("PRIVATE_STALE_B_USDT",240),
            ("PRIVATE_STALE_C_USDT",600),("PRIVATE_STALE_D_USDT",1200)
        };
        public List<string> Paths {get;}=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal("api.binance.com",request.RequestUri!.Host);
            Assert.Empty(request.RequestUri.Query);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("X-MBX-APIKEY"));
            var path=request.RequestUri.AbsolutePath;
            Paths.Add(path);
            if(path=="/api/v3/exchangeInfo")
            {
                if(failInfo) return new(HttpStatusCode.BadRequest);
                var info=JsonSerializer.Serialize(new { symbols=Markets.Select(m=>m.Symbol).Append("PRIVATE_INVALIDUSDT")
                    .Select(symbol=>new {symbol,status="TRADING",quoteAsset="USDT",isSpotTradingAllowed=true}) });
                return new(HttpStatusCode.OK){Content=new StringContent(info)};
            }
            Assert.Equal("/api/v3/ticker/24hr",path);
            await Task.Delay(10,ct);
            if(failTicker) return new(HttpStatusCode.TooManyRequests);
            var now=DateTimeOffset.UtcNow;
            object Ticker(string symbol,object closeTime)=>new {symbol,lowPrice="100",highPrice="103",
                quoteVolume="2000000",bidPrice="100",askPrice="100.1",closeTime};
            var rows=Markets.Select(m=>Ticker(m.Symbol,now.AddSeconds(-m.AgeSeconds).ToUnixTimeMilliseconds())).ToList();
            rows.Add(Ticker("PRIVATE_INVALIDUSDT","bad-time"));
            rows.Add(Ticker("PRIVATE_OUTSIDEUSDT",now.AddMinutes(-60).ToUnixTimeMilliseconds()));
            if(duplicateTicker) rows.Add(rows[0]);
            var result=new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(rows))};
            result.Headers.TryAddWithoutValidation("Age","99999999");
            result.Headers.TryAddWithoutValidation("X-Diagnostic-Private","PRIVATE_HEADER");
            return result;
        }
    }

    private static string Tag(Measurement metric,string key)
    {
        var tag=Assert.Single(metric.Tags);
        Assert.Equal(key,tag.Key);
        return Assert.IsType<string>(tag.Value);
    }

    [Fact]
    public async Task TwoExistingPublicRequestsEmitOnlyAggregateTimingAndAgeBuckets()
    {
        using var capture=new Capture();
        using var handler=new Handler();
        using var http=new HttpClient(handler);
        var coverage=await new DanielBinancePublicClient(http).ReadCoverageAsync(default);
        Assert.Equal(new[]{"/api/v3/exchangeInfo","/api/v3/ticker/24hr"},handler.Paths);
        Assert.Equal(10,coverage.ExpectedMarkets);
        Assert.Equal(4,coverage.Observations.Count);
        Assert.Equal(6,coverage.RejectedTickers.Count);
        Assert.Empty(coverage.MissingTickers);
        Assert.False(coverage.TradingAuthorized);
        Assert.Equal(5,coverage.RejectionReasons.Values.Count(x=>x=="STALE_OR_FUTURE_DATA"));
        var metrics=capture.Read();
        var duration=Assert.Single(metrics,x=>x.Name==Duration);
        Assert.True(double.IsFinite(duration.Value) && duration.Value>=0);
        Assert.Equal("completed",Tag(duration,"outcome"));
        var age=metrics.Where(x=>x.Name==Ages).ToDictionary(x=>Tag(x,"bucket"),x=>x.Value,StringComparer.Ordinal);
        Assert.Equal(8,age.Count);
        foreach(var bucket in new[]{"future","0_30s","30_60s","60_90s","90_120s","300_900s","over_900s"})
            Assert.Equal(1d,age[bucket]);
        Assert.Equal(2d,age["120_300s"]);
        Assert.Equal(9,metrics.Length);
        Assert.Equal(9d,age.Values.Sum());
    }

    [Fact]
    public async Task FailedTickerRecordsFailureDurationButNoTimestampOrRetry()
    {
        using var capture=new Capture();
        using var handler=new Handler(failTicker:true);
        using var http=new HttpClient(handler);
        var client=new DanielBinancePublicClient(http);
        await Assert.ThrowsAsync<HttpRequestException>(()=>client.ReadCoverageAsync(default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>client.ReadCoverageAsync(default));
        Assert.Equal(new[]{"/api/v3/exchangeInfo","/api/v3/ticker/24hr"},handler.Paths);
        var metric=Assert.Single(capture.Read());
        Assert.Equal(Duration,metric.Name);
        Assert.Equal("failed",Tag(metric,"outcome"));
        Assert.True(double.IsFinite(metric.Value) && metric.Value>=0);
    }

    [Fact]
    public async Task NoTickerAttemptProducesNoTickerMetrics()
    {
        using var capture=new Capture();
        using var handler=new Handler(failInfo:true);
        using var http=new HttpClient(handler);
        await Assert.ThrowsAsync<HttpRequestException>(()=>new DanielBinancePublicClient(http).ReadCoverageAsync(default));
        Assert.Equal("/api/v3/exchangeInfo",Assert.Single(handler.Paths));
        Assert.Empty(capture.Read());
    }

    [Fact]
    public async Task MalformedCompleteResponseDoesNotEmitPartialAgeCounts()
    {
        using var capture=new Capture();
        using var handler=new Handler(duplicateTicker:true);
        using var http=new HttpClient(handler);
        await Assert.ThrowsAsync<FormatException>(()=>new DanielBinancePublicClient(http).ReadCoverageAsync(default));
        Assert.Equal(2,handler.Paths.Count);
        var metric=Assert.Single(capture.Read());
        Assert.Equal(Duration,metric.Name);
        Assert.Equal("completed",Tag(metric,"outcome"));
    }

    [Fact]
    public async Task ThrowingListenerCannotChangeCoverageOrRequestCount()
    {
        using var capture=new Capture(throwOnMeasurement:true);
        using var handler=new Handler();
        using var http=new HttpClient(handler);
        var coverage=await new DanielBinancePublicClient(http).ReadCoverageAsync(default);
        Assert.Equal(4,coverage.Observations.Count);
        Assert.Equal(6,coverage.RejectedTickers.Count);
        Assert.False(coverage.TradingAuthorized);
        Assert.Equal(2,handler.Paths.Count);
        Assert.True(capture.Calls>0);
    }
}
