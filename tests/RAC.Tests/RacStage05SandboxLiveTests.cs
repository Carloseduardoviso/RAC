using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Infrastructure;

namespace RAC.Tests;

// Manual, one-shot sandbox contract test only. Never registered with API/worker,
// never alters the source release gate or operational DB. The explicit run ID
// is logged before submission and must never be reused for a new order.
public sealed class RacStage05SandboxFactAttribute : FactAttribute
{
    public RacStage05SandboxFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RAC_STAGE05_SANDBOX_CONSENT") != "FICTITIOUS_TESTNET_ONLY")
            Skip = "Explicit manual Testnet authorization required.";
    }
}

public sealed class RacStage05SandboxLiveTests
{
    private const string Symbol = "BTCUSDT";
    private const decimal MaxFictitiousNotional = 20m;
    private static string DecimalText(decimal v) => v.ToString("0.################",CultureInfo.InvariantCulture);
    private static decimal ReadDecimal(JsonElement row,string name) =>
        decimal.Parse(row.GetProperty(name).GetString()!,CultureInfo.InvariantCulture);

    // Reject any destination other than the fixed Binance Spot Testnet host;
    // reject arbitrary mutations, including transfers, withdrawals, or cancel-all.
    private sealed class SandboxOnlyHandler(HttpMessageHandler inner, string prefix):DelegatingHandler(inner)
    {
        private readonly HashSet<string> mutations = new(StringComparer.Ordinal);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var u=request.RequestUri;
            if(u is null || u.Scheme!="https" || u.Host!="testnet.binance.vision" || u.Port!=443 ||
                !string.IsNullOrEmpty(u.UserInfo))
                throw new InvalidOperationException("Non-Testnet destination blocked.");
            if(request.Method==HttpMethod.Get)
            {
                if(u.AbsolutePath is not ("/api/v3/time" or "/api/v3/account" or "/api/v3/exchangeInfo" or "/api/v3/ticker/price" or "/api/v3/ticker/bookTicker" or "/api/v3/order"))
                    throw new InvalidOperationException("Unexpected Testnet GET.");
                if(u.AbsolutePath=="/api/v3/order" && !new[]{"-b","-s","-l"}.Any(s=>u.Query.Contains("origClientOrderId="+prefix+s+"&",StringComparison.Ordinal)))
                    throw new InvalidOperationException("Only own test order may be queried.");
            }
            else
            {
                if(u.AbsolutePath!="/api/v3/order" || !u.Query.Contains("symbol=BTCUSDT&",StringComparison.Ordinal))
                    throw new InvalidOperationException("Unexpected sandbox mutation.");
                string? key=null;
                if(request.Method==HttpMethod.Post)
                {
                    foreach(var (suffix,side,kind) in new[]{("-b","BUY","MARKET"),("-s","SELL","MARKET"),("-l","BUY","LIMIT_MAKER")})
                        if(u.Query.Contains("newClientOrderId="+prefix+suffix+"&",StringComparison.Ordinal)
                            && u.Query.Contains("side="+side+"&",StringComparison.Ordinal)
                            && u.Query.Contains("type="+kind+"&",StringComparison.Ordinal)) key="POST"+suffix;
                }
                else if(request.Method==HttpMethod.Delete &&
                    u.Query.Contains("origClientOrderId="+prefix+"-l&",StringComparison.Ordinal)) key="DELETE-l";
                if(key is null || !mutations.Add(key))
                    throw new InvalidOperationException("Non-authorized or repeated sandbox mutation blocked.");
            }
            return base.SendAsync(request,ct);
        }
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls {get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
        }
    }

    [Fact]
    public async Task SandboxGuardBlocksProductionUnrelatedAndRepeatedMutations()
    {
        var prefix="RAC05-0123456789abcdef";
        using var inner=new CountingHandler();
        using var http=new HttpClient(new SandboxOnlyHandler(inner,prefix));
        string path="/api/v3/order?symbol=BTCUSDT&side=BUY&type=MARKET&quantity=0.0001&newClientOrderId="+prefix+"-b&timestamp=1";
        await Assert.ThrowsAsync<InvalidOperationException>(()=>http.PostAsync("https://api.binance.com"+path,null));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>http.DeleteAsync("https://testnet.binance.vision/api/v3/openOrders?symbol=BTCUSDT"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>http.PostAsync("https://testnet.binance.vision"+path.Replace(prefix,"UNRELATED"),null));
        Assert.Equal(0,inner.Calls);
        using var ok=await http.PostAsync("https://testnet.binance.vision"+path,null);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>http.PostAsync("https://testnet.binance.vision"+path,null));
        Assert.Equal(1,inner.Calls);
    }

    [RacStage05SandboxFact]
    public async Task OneFictitiousBuySellAndOwnLimitCancellation()
    {
        Assert.True(OperatingSystem.IsWindows());
        Assert.False(TestnetExecutionPolicy.SubmissionExplicitlyAllowed);
        var id=Environment.GetEnvironmentVariable("RAC_STAGE05_SANDBOX_ID");
        Assert.True(id is {Length:16} && id.All(Uri.IsHexDigit),"Missing explicit fresh sandbox run ID.");
        var prefix="RAC05-"+id;
        var store=new BinanceTestnetCredentialStore();
        Assert.True(store.IsConfigured,"Separate Testnet credentials required.");
        using var http=new HttpClient(new SandboxOnlyHandler(new HttpClientHandler
        {AllowAutoRedirect=false, UseCookies=false, UseDefaultCredentials=false, Credentials=null},prefix))
        {BaseAddress=new Uri("https://testnet.binance.vision/"),Timeout=TimeSpan.FromSeconds(15)};
        var client=new BinanceTestnetOrderClient(http,store);
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct=deadline.Token;
        foreach(var suffix in new[]{"-b","-s","-l"})
            Assert.Null(await client.QueryAsync(Symbol,prefix+suffix,ct));
        Console.WriteLine($"SANDBOX_RUN={prefix} HOST=testnet.binance.vision MAX_FICTITIOUS_NOTIONAL={MaxFictitiousNotional} OPERATIONAL_GATE=false");
        var f=await client.FiltersAsync(Symbol,ct);
        var price=await client.TickerAsync(Symbol,ct);
        var step=f.MarketStepSize>0?f.MarketStepSize:f.StepSize;
        var qty=decimal.Ceiling(Math.Max(f.MinNotional*2,10m)/price/step)*step;
        qty=TestnetOrderValidation.ValidateQuantity(qty,price,f);
        Assert.InRange(qty*price,f.MinNotional,MaxFictitiousNotional);
        Assert.True(await client.AvailableAsync("USDT",ct)>=MaxFictitiousNotional);
        var before=await client.AvailableAsync("BTC",ct);

        Console.WriteLine($"INTENT {prefix}-b BUY");
        TestnetExchangeOrder buy;
        try { buy=await client.MarketAsync(Symbol,"BUY",qty,prefix+"-b",ct); }
        catch (Exception ex) { throw new InvalidOperationException($"BUY outcome uncertain; reconcile {prefix}-b before any retry ({ex.GetType().Name})."); }
        buy=(await client.QueryAsync(Symbol,prefix+"-b",ct)) ?? throw new InvalidOperationException("BUY not reconciled.");
        Assert.Equal("FILLED",buy.Status);
        Assert.Equal(prefix+"-b",buy.ClientOrderId);
        Assert.True(buy.ExecutedQuantity>0 && buy.ExecutedQuantity<=qty);
        Console.WriteLine($"CONFIRMED {prefix}-b {buy.Status}");

        var delta=(await client.AvailableAsync("BTC",ct))-before;
        var sellQty=decimal.Floor(Math.Min(delta,buy.ExecutedQuantity)/step)*step;
        var sellPrice=await client.TickerAsync(Symbol,ct);
        sellQty=TestnetOrderValidation.ValidateQuantity(sellQty,sellPrice,f);
        Assert.InRange(sellQty*sellPrice,f.MinNotional,MaxFictitiousNotional);
        Console.WriteLine($"INTENT {prefix}-s SELL");
        TestnetExchangeOrder sell;
        try { sell=await client.MarketAsync(Symbol,"SELL",sellQty,prefix+"-s",ct); }
        catch (Exception ex) { throw new InvalidOperationException($"SELL outcome uncertain; reconcile {prefix}-s before any retry ({ex.GetType().Name})."); }
        sell=(await client.QueryAsync(Symbol,prefix+"-s",ct)) ?? throw new InvalidOperationException("SELL not reconciled.");
        Assert.Equal("FILLED",sell.Status);
        Assert.Equal(prefix+"-s",sell.ClientOrderId);
        Assert.Equal(sellQty,sell.ExecutedQuantity);
        Console.WriteLine($"CONFIRMED {prefix}-s {sell.Status}");

        // Test-only LIMIT_MAKER placement, used solely to exercise the existing
        // CancelAsync against a newly created own order. Never crosses the book.
        using var exchange=JsonDocument.Parse(await http.GetStringAsync("api/v3/exchangeInfo?symbol="+Symbol,ct));
        var tick=ReadDecimal(exchange.RootElement.GetProperty("symbols")[0].GetProperty("filters")
            .EnumerateArray().Single(x=>x.GetProperty("filterType").GetString()=="PRICE_FILTER"),"tickSize");
        using var book=JsonDocument.Parse(await http.GetStringAsync("api/v3/ticker/bookTicker?symbol="+Symbol,ct));
        var bid=ReadDecimal(book.RootElement,"bidPrice");
        Assert.True(tick>0 && bid>0);
        var limitPrice=decimal.Floor(bid*0.99m/tick)*tick;
        var limitQty=decimal.Ceiling(Math.Max(f.MinNotional*2,10m)/limitPrice/f.StepSize)*f.StepSize;
        Assert.InRange(limitQty,f.MinQty,f.MaxQty);
        Assert.InRange(limitQty*limitPrice,f.MinNotional,MaxFictitiousNotional);
        Assert.True(await client.AvailableAsync("USDT",ct)>=MaxFictitiousNotional);
        Console.WriteLine($"INTENT {prefix}-l LIMIT_MAKER");
        var limitId=prefix+"-l";
        try
        {
            await PlaceLimitOnlyAsync(http,store,limitId,limitPrice,limitQty,ct);
        }
        catch(Exception ex)
        {
            throw new InvalidOperationException($"LIMIT outcome uncertain; reconcile and cancel own {limitId} before retry ({ex.GetType().Name}).");
        }
        var limit=await client.QueryAsync(Symbol,limitId,ct);
        Assert.NotNull(limit);
        // Even if part of a limit was filled, cancel the remaining quantity.
        if(limit.Status is "NEW" or "PARTIALLY_FILLED")
        {
            var cancelled=await client.CancelAsync(Symbol,limitId,ct);
            Assert.Equal(limit.OrderId,cancelled.OrderId);
            Assert.Equal("CANCELED",cancelled.Status);
            Console.WriteLine($"CONFIRMED {limitId} CANCELED");
            Assert.Equal(0m,cancelled.ExecutedQuantity);
        }
        else throw new InvalidOperationException($"LIMIT did not remain cancelable: {limit.Status}; do not create a replacement.");
        Assert.False(TestnetExecutionPolicy.SubmissionExplicitlyAllowed);
        Console.WriteLine("STAGE05_TESTNET_TRANSPORT_BUY_SELL_CANCEL_OK");
    }

    private sealed class ReadOnlyHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.Method!=HttpMethod.Get)
                throw new InvalidOperationException("Sustained verification is read-only.");
            return base.SendAsync(request,ct);
        }
    }

    [RacStage05SustainedFact]
    public async Task ThirtyMinutesReadOnlyReconciliation()
    {
        Assert.True(OperatingSystem.IsWindows());
        Assert.False(TestnetExecutionPolicy.SubmissionExplicitlyAllowed);
        var id=Environment.GetEnvironmentVariable("RAC_STAGE05_SUSTAINED_ID");
        Assert.True(id is {Length:16} && id.All(Uri.IsHexDigit),"Specify the previously confirmed sandbox run.");
        var prefix="RAC05-"+id;
        using var http=new HttpClient(new ReadOnlyHandler(new SandboxOnlyHandler(new HttpClientHandler
        {AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,Credentials=null},prefix)))
        {BaseAddress=new Uri("https://testnet.binance.vision/"),Timeout=TimeSpan.FromSeconds(15)};
        var client=new BinanceTestnetOrderClient(http,new BinanceTestnetCredentialStore());
        using var ct=new CancellationTokenSource(TimeSpan.FromMinutes(35));
        var watch=System.Diagnostics.Stopwatch.StartNew();
        for(int i=0;i<=30;i++)
        {
            var buy=await client.QueryAsync(Symbol,prefix+"-b",ct.Token);
            var sell=await client.QueryAsync(Symbol,prefix+"-s",ct.Token);
            Assert.NotNull(buy);
            Assert.NotNull(sell);
            Assert.Equal("FILLED",buy.Status);
            Assert.Equal("FILLED",sell.Status);
            Assert.Equal(prefix+"-b",buy.ClientOrderId);
            Assert.Equal(prefix+"-s",sell.ClientOrderId);
            Assert.True(buy.ExecutedQuantity>=sell.ExecutedQuantity && sell.ExecutedQuantity>0);
            Assert.True(await client.TickerAsync(Symbol,ct.Token)>0);
            Assert.False(TestnetExecutionPolicy.SubmissionExplicitlyAllowed);
            Console.WriteLine($"TESTNET_READONLY_SAMPLE={i+1}/31 UTC={DateTimeOffset.UtcNow:O} ELAPSED={watch.Elapsed.TotalSeconds:F1} BUY=FILLED SELL=FILLED");
            if(i<30) await Task.Delay(TimeSpan.FromMinutes(1),ct.Token);
        }
        Assert.True(watch.Elapsed>=TimeSpan.FromMinutes(30));
        Console.WriteLine("STAGE05_SUSTAINED_READONLY_OK SAMPLES=31 MUTATIONS=0");
    }

    private static async Task PlaceLimitOnlyAsync(HttpClient http,BinanceTestnetCredentialStore store,
        string id,decimal price,decimal quantity,CancellationToken ct)
    {
        using var time=JsonDocument.Parse(await http.GetStringAsync("api/v3/time",ct));
        var timestamp=time.RootElement.GetProperty("serverTime").GetInt64();
        var (key,secret)=store.Load();
        var parameters="symbol="+Symbol+"&side=BUY&type=LIMIT_MAKER&quantity="+DecimalText(quantity)+
            "&price="+DecimalText(price)+"&newClientOrderId="+id+"&newOrderRespType=RESULT&recvWindow=5000&timestamp="+timestamp;
        var bytes=Encoding.UTF8.GetBytes(secret);
        try
        {
            var signature=Convert.ToHexString(HMACSHA256.HashData(bytes,Encoding.UTF8.GetBytes(parameters))).ToLowerInvariant();
            using var request=new HttpRequestMessage(HttpMethod.Post,"api/v3/order?"+parameters+"&signature="+signature);
            request.Headers.TryAddWithoutValidation("X-MBX-APIKEY",key);
            using var response=await http.SendAsync(request,ct);
            if(!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Testnet HTTP {(int)response.StatusCode}");
        }
        finally {CryptographicOperations.ZeroMemory(bytes);}
    }
}

public sealed class RacStage05SustainedFactAttribute : FactAttribute
{
    public RacStage05SustainedFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_STAGE05_SUSTAINED_ID") is null)
            Skip="Explicit existing sandbox run ID required for read-only sustained verification.";
    }
}
