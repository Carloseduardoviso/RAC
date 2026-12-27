using System.Net;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class BrokerPublicMarketTests
{
    [Fact]
    public void Account_identity_rejects_invalid_provider_empty_id_and_unknown_environment()
    {
        Assert.Throws<ArgumentException>(() => new BrokerAccountScope(Guid.Empty, "BINANCE", BrokerEnvironment.Paper));
        Assert.Throws<ArgumentException>(() => new BrokerAccountScope(Guid.NewGuid(), "../binance", BrokerEnvironment.Paper));
        Assert.Throws<ArgumentException>(() => new BrokerAccountScope(Guid.NewGuid(), "BINANCE", (BrokerEnvironment)99));
    }

    [Fact]
    public async Task Registered_adapter_uses_exact_provider_and_preserves_account_isolation()
    {
        var adapter = new Adapter();
        var registry = new BrokerPublicMarketRegistry(new[] { adapter });
        var accountA = new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Paper);
        var accountB = new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Paper);
        var a = await registry.ReadAsync(accountA, default);
        var b = await registry.ReadAsync(accountB, default);
        Assert.Equal(accountA, a.Account);
        Assert.Equal(accountB, b.Account);
        Assert.NotEqual(a.Account, b.Account);
        Assert.Equal(2, adapter.Calls);
        Assert.Single(registry.Available);
        Assert.Equal("BINANCE", registry.Available[0].Provider);
        Assert.Equal(BrokerEnvironment.Paper, registry.Available[0].Environment);
    }

    [Fact]
    public async Task Unknown_provider_real_and_testnet_fail_without_adapter_call()
    {
        var adapter = new Adapter();
        var registry = new BrokerPublicMarketRegistry(new[] { adapter });
        foreach (var scope in new[]
        {
            new BrokerAccountScope(Guid.NewGuid(), "KRAKEN", BrokerEnvironment.Paper),
            new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Real),
            new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Testnet)
        })
            await Assert.ThrowsAsync<InvalidOperationException>(() => registry.ReadAsync(scope, default));
        Assert.Equal(0, adapter.Calls);
        Assert.Throws<ArgumentException>(() => new BrokerPublicMarketRegistry(new[] { adapter, adapter }));
    }

    [Fact]
    public async Task Mismatched_provider_data_rejected()
    {
        var adapter = new Adapter("KRAKEN");
        var registry = new BrokerPublicMarketRegistry(new[] { adapter });
        await Assert.ThrowsAsync<InvalidOperationException>(() => registry.ReadAsync(
            new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Paper), default));
    }

    [Fact]
    public async Task Binance_adapter_uses_existing_public_get_and_returns_identified_snapshot()
    {
        using var handler = new Handler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://data-api.binance.vision/") };
        IBrokerPublicMarketAdapter adapter = new BinancePublicMarketClient(http);
        var result = await adapter.ReadSnapshotAsync(default);
        Assert.Equal("BINANCE", result.Provider);
        Assert.Equal(BrokerEnvironment.Paper, result.Environment);
        Assert.Equal(new MarketPricePoint("BTCUSDT", 42.5m), Assert.Single(result.Prices));
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("https://example.invalid/")]
    [InlineData("http://data-api.binance.vision/")]
    [InlineData("https://data-api.binance.vision:8443/")]
    [InlineData("https://data-api.binance.vision/other/")]
    public async Task Binance_public_snapshot_rejects_unapproved_base_address(string address)
    {
        using var handler = new Handler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri(address) };
        IBrokerPublicMarketAdapter adapter = new BinancePublicMarketClient(http);
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.ReadSnapshotAsync(default));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Binance_public_snapshot_rejects_credential_headers_before_request()
    {
        using var handler = new Handler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://data-api.binance.vision/") };
        http.DefaultRequestHeaders.Add("X-MBX-APIKEY", "synthetic-test-marker");
        IBrokerPublicMarketAdapter adapter = new BinancePublicMarketClient(http);
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.ReadSnapshotAsync(default));
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("negative")]
    [InlineData("unknown")]
    [InlineData("future")]
    public async Task Unreliable_market_snapshot_fails_closed(string kind)
    {
        var registry = new BrokerPublicMarketRegistry(new[] { new InvalidAdapter(kind) });
        await Assert.ThrowsAsync<InvalidOperationException>(() => registry.ReadAsync(
            new BrokerAccountScope(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Paper), default));
    }

    [Fact]
    public async Task Stage10_stale_public_reference_is_not_published()
    {
        var adapter = new PublicationAdapter
        {
            Response = a => new("BINANCE", BrokerEnvironment.Paper, DateTimeOffset.UtcNow.AddMinutes(-4),
                [new MarketPricePoint("BTCUSDT", 1m)])
        };
        var registry = new BrokerPublicMarketRegistry([adapter]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => registry.ReadAsync(PaperAccount(), default));
    }

    [Fact]
    public async Task Stage10_cancelled_read_cannot_publish_even_when_adapter_ignores_token()
    {
        using var stop = new CancellationTokenSource();
        var adapter = new PublicationAdapter
        {
            Response = a =>
            {
                stop.Cancel();
                return a.Fresh();
            }
        };
        var registry = new BrokerPublicMarketRegistry([adapter]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => registry.ReadAsync(PaperAccount(), stop.Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stage10_identity_drift_after_dispatch_cannot_publish(bool provider)
    {
        var adapter = new PublicationAdapter
        {
            Response = a =>
            {
                if (provider) a.Provider = "KRAKEN";
                else a.Environment = BrokerEnvironment.Real;
                // The returned label still claims the original scope.
                return a.Fresh();
            }
        };
        var registry = new BrokerPublicMarketRegistry([adapter]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => registry.ReadAsync(PaperAccount(), default));
    }

    [Fact]
    public async Task Stage10_excess_snapshot_is_rejected_without_enumeration()
    {
        var oversized = new CountedPrices(RacMarketSymbols.Supported.Length + 1, true);
        var adapter = new PublicationAdapter { Response = a => a.Fresh() with { Prices = oversized } };
        var registry = new BrokerPublicMarketRegistry([adapter]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => registry.ReadAsync(PaperAccount(), default));
        Assert.False(oversized.Enumerated);
    }

    [Fact]
    public async Task Stage10_inconsistent_snapshot_count_is_rejected()
    {
        var inconsistent = new CountedPrices(2, false);
        var adapter = new PublicationAdapter { Response = a => a.Fresh() with { Prices = inconsistent } };
        var registry = new BrokerPublicMarketRegistry([adapter]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => registry.ReadAsync(PaperAccount(), default));
    }

    private static BrokerAccountScope PaperAccount() => new(Guid.NewGuid(), "BINANCE", BrokerEnvironment.Paper);

    private sealed class PublicationAdapter : IBrokerPublicMarketAdapter
    {
        public string Provider { get; set; } = "BINANCE";
        public BrokerEnvironment Environment { get; set; } = BrokerEnvironment.Paper;
        public required Func<PublicationAdapter, BrokerPublicMarketSnapshot> Response { get; init; }
        public BrokerPublicMarketSnapshot Fresh() => new("BINANCE", BrokerEnvironment.Paper, DateTimeOffset.UtcNow,
            [new MarketPricePoint("BTCUSDT", 1m)]);
        public Task<BrokerPublicMarketSnapshot> ReadSnapshotAsync(CancellationToken ct) => Task.FromResult(Response(this));
    }

    private sealed class CountedPrices(int count, bool throwOnEnumerate) : IReadOnlyList<MarketPricePoint>
    {
        public int Count => count;
        public bool Enumerated { get; private set; }
        public MarketPricePoint this[int index] => throw new NotSupportedException("Synthetic index sentinel");
        public IEnumerator<MarketPricePoint> GetEnumerator()
        {
            Enumerated = true;
            if (throwOnEnumerate) throw new NotSupportedException("Oversize list must not be enumerated.");
            yield return new MarketPricePoint("BTCUSDT", 1m);
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class InvalidAdapter(string kind) : IBrokerPublicMarketAdapter
    {
        public string Provider => "BINANCE";
        public BrokerEnvironment Environment => BrokerEnvironment.Paper;
        public Task<BrokerPublicMarketSnapshot> ReadSnapshotAsync(CancellationToken ct)
        {
            MarketPricePoint[] quotes = kind switch
            {
                "empty" => [],
                "duplicate" => [new("BTCUSDT", 1m), new("BTCUSDT", 2m)],
                "negative" => [new("BTCUSDT", -1m)],
                "unknown" => [new("UNKNOWN", 1m)],
                _ => [new("BTCUSDT", 1m)]
            };
            return Task.FromResult(new BrokerPublicMarketSnapshot(Provider, Environment,
                kind == "future" ? DateTimeOffset.UtcNow.AddDays(1) : DateTimeOffset.UtcNow, quotes));
        }
    }

    private sealed class Adapter(string responseProvider = "BINANCE") : IBrokerPublicMarketAdapter
    {
        public string Provider => "BINANCE";
        public BrokerEnvironment Environment => BrokerEnvironment.Paper;
        public int Calls { get; private set; }
        public Task<BrokerPublicMarketSnapshot> ReadSnapshotAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Calls++;
            return Task.FromResult(new BrokerPublicMarketSnapshot(responseProvider, Environment,
                DateTimeOffset.UtcNow, new[] { new MarketPricePoint("BTCUSDT", 1m) }));
        }
    }

    private sealed class Handler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("data-api.binance.vision", request.RequestUri!.Host);
            Assert.Equal("/api/v3/ticker/price", request.RequestUri.AbsolutePath);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("X-MBX-APIKEY"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[{\"symbol\":\"BTCUSDT\",\"price\":\"42.5\"}]")
            });
        }
    }
}
