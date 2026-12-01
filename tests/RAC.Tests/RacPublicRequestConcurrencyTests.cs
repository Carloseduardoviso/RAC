using System.Net;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class RacPublicRequestConcurrencyTests
{
    private sealed class Stub : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            var response = new HttpResponseMessage((HttpStatusCode)418);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(3));
            return Task.FromResult(response);
        }
    }
    [Fact]
    public async Task FivePublicClientsShareBanAndFailClosed()
    {
        var gate = new RacPublicRequestGate(TimeProvider.System);
        var budget = new RacPublicWeightBudget(TimeProvider.System);
        var stub = new Stub();
        using var daniel = new HttpClient(new RacPublicRequestHandler(gate, TimeProvider.System, budget){InnerHandler=stub});
        using var samuel = new HttpClient(new RacPublicRequestHandler(gate, TimeProvider.System, budget){InnerHandler=stub});
        using var lucas = new HttpClient(new RacPublicRequestHandler(gate, TimeProvider.System, budget){InnerHandler=stub});
        using var paper = new HttpClient(new RacPublicRequestHandler(gate, TimeProvider.System, budget){InnerHandler=stub});
        using var portfolio = new HttpClient(new RacPublicRequestHandler(gate, TimeProvider.System, budget){InnerHandler=stub});
        async Task<bool> Query(HttpClient client, string path, string host = "api.binance.com")
        {
            try { using var response = await client.GetAsync("https://" + host + "/api/v3/" + path); return (int)response.StatusCode == 418; }
            catch(HttpRequestException) { return false; }
        }
        var results = await Task.WhenAll(Task.Run(()=>Query(daniel,"ticker/24hr")), Task.Run(()=>Query(samuel,"depth?symbol=BTCUSDT")), Task.Run(()=>Query(lucas,"time")), Task.Run(()=>Query(paper,"klines?symbol=BTCUSDT","data-api.binance.vision")), Task.Run(()=>Query(portfolio,"ticker/price","data-api.binance.vision")));
        Assert.Single(results, x=>x);
        Assert.Equal(1,stub.Calls);
    }
}
