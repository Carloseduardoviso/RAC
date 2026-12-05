using System.Net;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class RacPublicRequestHandlerTests
{
    private sealed class Stub(HttpStatusCode status):HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            var response=new HttpResponseMessage(status);
            response.Headers.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(3));
            return Task.FromResult(response);
        }
    }
    [Fact]
    public async Task SharedBlockPreventsOtherClientRequestsButNotTestnet()
    {
        var gate=new RacPublicRequestGate(TimeProvider.System);
        var limited=new Stub(HttpStatusCode.TooManyRequests);
        var other=new Stub(HttpStatusCode.OK);
        using var first=new HttpClient(new RacPublicRequestHandler(gate,TimeProvider.System){InnerHandler=limited});
        using var second=new HttpClient(new RacPublicRequestHandler(gate,TimeProvider.System){InnerHandler=other});
        Assert.Equal(HttpStatusCode.TooManyRequests,(await first.GetAsync("https://api.binance.com/api/v3/time")).StatusCode);
        await Assert.ThrowsAsync<HttpRequestException>(()=>second.GetAsync("https://api.binance.com/api/v3/depth?symbol=BTCUSDT"));
        await Assert.ThrowsAsync<HttpRequestException>(()=>second.GetAsync("https://data-api.binance.vision/api/v3/klines"));
        Assert.Equal(0,other.Calls);
        Assert.Equal(HttpStatusCode.OK,(await second.GetAsync("https://testnet.binance.vision/api/v3/time")).StatusCode);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>second.GetAsync("https://api.binance.com/api/v3/account"));
        Assert.Equal(1,other.Calls);
    }
    private sealed class TimestampStub : HttpMessageHandler
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<long> Times=new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Times.Enqueue(System.Diagnostics.Stopwatch.GetTimestamp());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
    [Fact]
    public async Task ConcurrentPublicAliasesWaitTheirTurnWithoutArtificialCooldownErrors()
    {
        var gate=new RacPublicRequestGate(TimeProvider.System);
        var stub=new TimestampStub();
        using var first=new HttpClient(new RacPublicRequestHandler(gate,TimeProvider.System){InnerHandler=stub});
        using var second=new HttpClient(new RacPublicRequestHandler(gate,TimeProvider.System){InnerHandler=stub});
        using var third=new HttpClient(new RacPublicRequestHandler(gate,TimeProvider.System){InnerHandler=stub});
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var responses=await Task.WhenAll(
            first.GetAsync("https://api.binance.com/api/v3/time",timeout.Token),
            second.GetAsync("https://data-api.binance.vision/api/v3/ticker/price",timeout.Token),
            third.GetAsync("https://data-api.binance.vision/api/v3/klines?symbol=BTCUSDT",timeout.Token));
        foreach(var response in responses)
        {
            using(response) Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        }
        var times=stub.Times.ToArray();
        Assert.Equal(3,times.Length);
        for(var i=1;i<times.Length;i++)
            Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(times[i-1],times[i])>=TimeSpan.FromMilliseconds(1800));
    }
    [Theory]
    [InlineData("https://data-api.binance.vision/api/v3/ticker/price")]
    [InlineData("https://data-api.binance.vision/api/v3/klines?symbol=BTCUSDT")]
    [InlineData("https://testnet.binance.vision/api/v3/ping")]
    [InlineData("https://testnet.binance.vision/api/v3/exchangeInfo?symbol=BTCUSDT")]
    public async Task NewlyIntegratedPublicEndpointsAreAllowed(string url)
    {
        var stub = new Stub(HttpStatusCode.OK);
        using var client = new HttpClient(new RacPublicRequestHandler(new RacPublicRequestGate(TimeProvider.System), TimeProvider.System, new RacPublicWeightBudget(TimeProvider.System)) { InnerHandler = stub });
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, stub.Calls);
    }
}
