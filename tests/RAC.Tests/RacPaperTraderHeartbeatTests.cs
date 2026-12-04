using RAC.Api;
using RAC.Api.Services;
using RAC.Application;
using RAC.Domain;
using Xunit;

namespace RAC.Tests;

public sealed class RacPaperTraderHeartbeatTests
{
    [Fact]
    public void Twelve_symbols_bind_to_exact_registry_id_and_are_isolated()
    {
        var monitor = new RacAgentHeartbeatMonitor();
        var paper = new RacPaperTraderHeartbeat(monitor);
        Assert.Equal(12, RacMarketSymbols.Supported.Length);
        foreach (var symbol in RacMarketSymbols.Supported)
            Assert.Equal("NOT_OBSERVED", paper.Read(symbol).Status);
        paper.CommitSucceeded(["BTCUSDT"]);
        var btc = paper.Read("BTCUSDT");
        Assert.Equal("market-btc", btc.AgentId);
        Assert.Equal("IDLE", btc.Status);
        Assert.Equal(1, btc.Successes);
        Assert.False(btc.TradingAuthorized);
        foreach (var symbol in RacMarketSymbols.Supported.Where(x => x != "BTCUSDT"))
            Assert.Equal("NOT_OBSERVED", paper.Read(symbol).Status);
        paper.CommitSucceeded(RacMarketSymbols.Supported);
        Assert.Equal(2, paper.Read("BTCUSDT").Successes);
        foreach (var symbol in RacMarketSymbols.Supported.Where(x => x != "BTCUSDT"))
        {
            var view = paper.Read(symbol);
            Assert.Equal(RacOrganization.InitialTradingAgents.Single(x => x.Name + "USDT" == symbol).Id,
                view.AgentId);
            Assert.Equal("IDLE", view.Status);
            Assert.Equal(1, view.Successes);
            Assert.False(view.TradingAuthorized);
        }
    }

    [Fact]
    public void Unknown_or_duplicate_symbols_fail_before_any_publication()
    {
        var monitor = new RacAgentHeartbeatMonitor();
        var paper = new RacPaperTraderHeartbeat(monitor);
        Assert.Throws<ArgumentException>(() => paper.Read("INVALID"));
        Assert.Throws<ArgumentException>(() => paper.CommitSucceeded(["BTCUSDT", "INVALID"]));
        Assert.Throws<ArgumentException>(() => paper.CommitSucceeded(["BTCUSDT", "BTCUSDT"]));
        Assert.All(RacMarketSymbols.Supported, symbol =>
            Assert.Equal("NOT_OBSERVED", paper.Read(symbol).Status));
    }
}
