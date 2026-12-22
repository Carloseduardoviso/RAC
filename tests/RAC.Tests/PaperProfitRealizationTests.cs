using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RAC.Api.Services;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class PaperProfitRealizationTests
{
    private static PaperPosition Position(decimal quote = 105m, decimal stop = 95m) => new()
    {
        Symbol = "BTCUSDT", Quantity = 0.1m, EntryPriceBrl = 100m,
        EntryFeeBrl = 0.01m, StopPriceBrl = stop, LastPriceBrl = quote
    };

    [Fact]
    public void Positive_gross_change_does_not_imply_net_profit()
    {
        var result = PaperProfitRealizationPolicy.Evaluate(Position(100.1m), "AGUARDAR", 0.01m);
        Assert.Null(result);
        var signalExit = Assert.IsType<PaperProfitRealizationPolicy.Exit>(
            PaperProfitRealizationPolicy.Evaluate(Position(100.1m), "SAIDA_OBSERVACIONAL", 2m));
        Assert.True(signalExit.RealizedPnlBrl < 0m);
        Assert.Equal("SIGNAL_EXIT", signalExit.Reason);
    }

    [Fact]
    public void Approved_simulation_target_uses_net_costs_and_preserves_stop_priority()
    {
        var p = Position();
        var decision = Assert.IsType<PaperProfitRealizationPolicy.Exit>(
            PaperProfitRealizationPolicy.Evaluate(p, "AGUARDAR", 2m));
        Assert.Equal("PAPER_PROFIT_TARGET", decision.Reason);
        Assert.True(decision.NetReturnPct >= 2m);
        Assert.Equal(decision.PriceBrl * p.Quantity - decision.FeeBrl, decision.NetCashBrl);
        Assert.Equal(decision.NetCashBrl - p.Quantity * p.EntryPriceBrl - p.EntryFeeBrl, decision.RealizedPnlBrl);
        Assert.Null(PaperProfitRealizationPolicy.Evaluate(p, "AGUARDAR", null));
        Assert.Null(PaperProfitRealizationPolicy.Evaluate(p, "AGUARDAR", 10m));
        Assert.Equal("ATR_STOP", PaperProfitRealizationPolicy.Evaluate(Position(92m),
            "SAIDA_OBSERVACIONAL", 2m)!.Reason);
        Assert.Equal("SIGNAL_EXIT", PaperProfitRealizationPolicy.Evaluate(p,
            "SAIDA_OBSERVACIONAL", 2m)!.Reason);
    }

    [Fact]
    public void Invalid_target_or_testnet_conflict_fails_closed()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PaperProfitRealizationPolicy.ValidateTarget(0m));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PaperProfitRealizationPolicy.ValidateTarget(-1m));
        Assert.Throws<InvalidOperationException>(() =>
            PaperProfitRealizationPolicy.EnsurePaperOnly(2m, true, false));
        Assert.Throws<InvalidOperationException>(() =>
            PaperProfitRealizationPolicy.EnsurePaperOnly(2m, false, true));
        PaperProfitRealizationPolicy.EnsurePaperOnly(null, true, true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Target_is_opt_in_and_persists_virtual_cash_without_broker_orders(bool enabled)
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_PAPER_PROFIT_" +
                Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True")
            .Options;
        var factory = new Factory(options);
        try
        {
            var now = DateTimeOffset.UtcNow;
            await using (var seed = new RacDbContext(options))
            {
                await seed.Database.EnsureCreatedAsync();
                seed.PaperAccounts.Add(new PaperAccount
                {
                    Id = 1, CashBrl = 89.99m, Running = false, NextContributionUtc = now.AddDays(30)
                });
                seed.PaperPositions.Add(Position());
                seed.TestnetExecutionStates.Add(new TestnetExecutionState { Id = 1, Enabled = false });
                for (var i = 40; i >= 1; i--)
                {
                    var open = now.AddMinutes(-i - 1);
                    var index = 40 - i;
                    var close = 104m + (index / 2) * 0.05m + (index % 2 == 1 ? 0.15m : 0m);
                    seed.MarketCandles.Add(new MarketCandle
                    {
                        Symbol = "BTCUSDT", Interval = "1m", OpenUtc = open, CloseUtc = open.AddMinutes(1),
                        Open = close, High = close + 0.1m, Low = close - 0.1m, Close = close, Volume = 1m, Trades = 1
                    });
                }
                await seed.SaveChangesAsync();
            }
            using var http = new HttpClient(new SyntheticPrices()) { BaseAddress = new Uri("https://data-api.binance.vision/") };
            var service = new RacPaperTradingService(factory, new BinancePortfolioPricesClient(http),
                NullLogger<RacPaperTradingService>.Instance, minimumNetProfitPct: enabled ? 2m : null);
            await service.SetRunningAsync(true, "synthetic-test", default);
            await service.RunCycleAsync(default);
            await using var read = new RacDbContext(options);
            Assert.Empty(await read.Orders.ToListAsync());
            Assert.Empty(await read.TestnetOrders.ToListAsync());
            Assert.False((await read.TestnetExecutionStates.SingleAsync()).Enabled);
            if (!enabled)
            {
                Assert.Single(await read.PaperPositions.ToListAsync());
                Assert.Empty(await read.PaperFills.ToListAsync());
                return;
            }
            Assert.Empty(await read.PaperPositions.ToListAsync());
            var fill = await read.PaperFills.SingleAsync();
            Assert.Equal("SELL", fill.Side);
            Assert.Equal("PAPER_PROFIT_TARGET", fill.Reason);
            var decision = await read.PaperDecisionAudits.SingleAsync(x => x.Symbol == "BTCUSDT");
            Assert.Equal("COMPRA_OBSERVACIONAL", decision.Signal);
            Assert.Equal("BLOCKED_PROFIT_EXIT", decision.Outcome);
            var expected = PaperProfitRealizationPolicy.Evaluate(Position(), "AGUARDAR", 2m)!;
            Assert.Equal(expected.RealizedPnlBrl, fill.RealizedPnlBrl);
            Assert.Equal(89.99m + expected.NetCashBrl, (await read.PaperAccounts.SingleAsync()).CashBrl);
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    private sealed class SyntheticPrices : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/api/v3/ticker/price", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[{\"symbol\":\"USDTBRL\",\"price\":\"1\"},{\"symbol\":\"BTCUSDT\",\"price\":\"105\"}]",
                    Encoding.UTF8, "application/json")
            });
        }
    }
}