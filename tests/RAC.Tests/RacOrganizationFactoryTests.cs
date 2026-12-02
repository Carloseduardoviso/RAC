using RAC.Application;
namespace RAC.Tests;

public sealed class RacOrganizationFactoryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("BTC/USDT")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTU")]
    public void TradingRequiresValidAsset(string? asset)
        => Assert.Throws<ArgumentException>(()=>RacOrganizationFactory.Create("virtual-test","Test","PAPER_TRADING",asset));

    [Fact]
    public void SpecialistRejectsAsset()
        => Assert.Throws<ArgumentException>(()=>RacOrganizationFactory.Create("virtual-test","Test","AUDIT","BTC"));

    [Theory]
    [InlineData("MARKET_DISCOVERY","rebeca")]
    [InlineData("QUANTITATIVE_RESEARCH","rebeca")]
    [InlineData("CAPITAL_ANALYSIS","carlos")]
    [InlineData("LIQUIDITY_COST_ANALYSIS","carlos")]
    [InlineData("AUDIT","carlos")]
    [InlineData("EXCHANGE_HEALTH","ana")]
    [InlineData("PAPER_TRADING","ana")]
    public void ProposalNeverAuthorizesExecution(string role,string leader)
    {
        var p=RacOrganizationFactory.Create("virtual-test","Test",role,role=="PAPER_TRADING"?" btc ":null);
        Assert.Equal(role=="PAPER_TRADING"?"BTC":null,p.Asset);
        Assert.Equal(leader,p.ReportsTo);
        Assert.Equal("PENDING_HOMOLOGATION",p.State);
        Assert.False(p.TradingAuthorized);
    }
    [Theory]
    [InlineData("ana","AUDIT")]
    [InlineData("virtual-","AUDIT")]
    [InlineData("virtual-TEST","AUDIT")]
    [InlineData("virtual-test","RISK")]
    [InlineData("virtual-test","ARBITRARY_CODE")]
    public void RejectsUnsupportedIdentityOrRole(string id,string role)
        =>Assert.Throws<ArgumentException>(()=>RacOrganizationFactory.Create(id,"Test",role));
}
