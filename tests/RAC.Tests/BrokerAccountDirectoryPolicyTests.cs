using RAC.Application;
using RAC.Domain;

namespace RAC.Tests;

public sealed class BrokerAccountDirectoryPolicyTests
{
    private static BrokerAccountDirectoryPolicy Directory(IBrokerPublicMarketAdapter adapter) =>
        new(new BrokerPublicMarketRegistry([adapter]),
        [
            new("BINANCE",BrokerEnvironment.Paper,BrokerCapability.PublicReferenceQuotes),
            new("BINANCE",BrokerEnvironment.Testnet,BrokerCapability.SymbolFilters|BrokerCapability.SpotOrders),
            new("BINANCE",BrokerEnvironment.Real,BrokerCapability.PrivateBalances),
            new("KRAKEN",BrokerEnvironment.Paper,BrokerCapability.PublicReferenceQuotes)
        ]);

    [Fact]
    public void Provider_catalog_distinguishes_declarations_from_registered_adapters()
    {
        var policy = Directory(new Adapter());
        var paper = Assert.Single(policy.Providers,p=>p.Provider=="BINANCE" && p.Environment==BrokerEnvironment.Paper);
        Assert.Equal(BrokerCapability.PublicReferenceQuotes,paper.RegisteredCapabilities);
        Assert.All(policy.Providers.Where(p=>p!=paper),p=>
        {
            Assert.Equal(BrokerCapability.None,p.RegisteredCapabilities);
            Assert.NotEqual(BrokerCapability.None,p.DeclaredCapabilities);
            Assert.False(p.TradingAuthorized);
        });
        Assert.Throws<ArgumentException>(()=>new BrokerAccountDirectoryPolicy(new BrokerPublicMarketRegistry([new Adapter()]),
            [new("BINANCE",BrokerEnvironment.Paper,BrokerCapability.PrivateBalances)]));
        Assert.Throws<ArgumentException>(()=>new BrokerAccountDirectoryPolicy(new BrokerPublicMarketRegistry([new Adapter()]),
            [new("BINANCE",BrokerEnvironment.Paper,BrokerCapability.PublicReferenceQuotes),
             new("BINANCE",BrokerEnvironment.Paper,BrokerCapability.PublicReferenceQuotes)]));
    }

    [Fact]
    public void Only_registered_paper_read_state_is_permitted_and_default_is_disabled()
    {
        var policy=Directory(new Adapter());
        var paper=new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Paper);
        var draft=policy.Register([],paper,"Alpha","BRL");
        Assert.Equal(BrokerAccountState.Disabled,draft.State);
        var enabled=policy.Update([draft],paper,"Alpha","USDT",BrokerAccountState.PaperPublicReadEnabled);
        Assert.Equal(paper,enabled.Scope);
        Assert.Equal(BrokerAccountState.PaperPublicReadEnabled,enabled.State);
        Assert.False(enabled.TradingAuthorized);
        foreach(var scope in new[]
        {
            new BrokerAccountScope(Guid.NewGuid(),"KRAKEN",BrokerEnvironment.Paper),
            new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Testnet),
            new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Real)
        })
        {
            var inactive=policy.Register([],scope,"Draft","BRL");
            Assert.Equal(BrokerAccountState.Disabled,inactive.State);
            Assert.ThrowsAny<ArgumentException>(()=>policy.Update([inactive],scope,"Draft","BRL",BrokerAccountState.PaperPublicReadEnabled));
        }
        Assert.Throws<ArgumentException>(()=>policy.Register([],new BrokerAccountScope(Guid.NewGuid(),"KRAKEN",BrokerEnvironment.Testnet),"Draft","BRL"));
    }

    [Fact]
    public void Registration_rejects_duplicate_guid_alias_and_invalid_metadata()
    {
        var policy=Directory(new Adapter());
        var id=Guid.NewGuid();
        var paper=new BrokerAccountScope(id,"BINANCE",BrokerEnvironment.Paper);
        var first=policy.Register([],paper,"  Alpha  ","BRL");
        Assert.Equal("Alpha",first.DisplayName);
        Assert.Throws<ArgumentException>(()=>policy.Register([first],new BrokerAccountScope(id,"BINANCE",BrokerEnvironment.Testnet),"Other","BRL"));
        Assert.Throws<ArgumentException>(()=>policy.Register([first],new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Paper)," alpha ","BRL"));
        var separate=policy.Register([first],new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Testnet),"Alpha","BRL");
        Assert.NotEqual(first.Scope,separate.Scope);
        Assert.Throws<ArgumentException>(()=>policy.Register([],paper,"\nInvalid","BRL"));
        Assert.Throws<ArgumentException>(()=>policy.Register([],paper,"Alpha","brl"));
        Assert.Throws<ArgumentException>(()=>policy.Register([],paper,"Alpha","https://example.invalid"));
    }

    [Fact]
    public void Exact_scope_lookup_and_edit_reject_crossed_account_and_duplicate_alias()
    {
        var policy=Directory(new Adapter());
        var a=policy.Register([],new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Paper),"Alpha","BRL");
        var b=policy.Register([a],new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Paper),"Beta","BRL");
        var crossed=new BrokerAccountScope(a.Scope.AccountId,"BINANCE",BrokerEnvironment.Real);
        Assert.Throws<ArgumentException>(()=>policy.Get([a,b],crossed));
        Assert.Throws<ArgumentException>(()=>policy.Update([a,b],crossed,"Changed","USDT",BrokerAccountState.Disabled));
        Assert.Throws<ArgumentException>(()=>policy.Update([a,b],a.Scope,"beta","USDT",BrokerAccountState.Disabled));
        Assert.Throws<ArgumentException>(()=>policy.Get([a,a],a.Scope));
        var edited=policy.Update([a,b],a.Scope,"Renamed","USDT",BrokerAccountState.Disabled);
        Assert.Equal(a.Scope,edited.Scope);
        Assert.Equal("Renamed",edited.DisplayName);
        Assert.Equal("Alpha",a.DisplayName);
    }

    [Fact]
    public async Task Paper_read_checks_registration_and_state_before_adapter_dispatch()
    {
        var adapter=new Adapter();
        var policy=Directory(adapter);
        var a=policy.Register([],new BrokerAccountScope(Guid.NewGuid(),"BINANCE",BrokerEnvironment.Paper),"Alpha","BRL");
        var crossed=new BrokerAccountScope(a.Scope.AccountId,"BINANCE",BrokerEnvironment.Real);
        await Assert.ThrowsAsync<ArgumentException>(()=>policy.ReadRegisteredPaperQuotesAsync([a],crossed,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>policy.ReadRegisteredPaperQuotesAsync([a],a.Scope,default));
        Assert.Equal(0,adapter.Calls);
        var on=policy.Update([a],a.Scope,"Alpha","BRL",BrokerAccountState.PaperPublicReadEnabled);
        var snapshot=await policy.ReadRegisteredPaperQuotesAsync([on],a.Scope,default);
        Assert.Equal(a.Scope,snapshot.Account);
        Assert.Single(snapshot.Prices);
        Assert.Equal(1,adapter.Calls);
    }

    private sealed class Adapter : IBrokerPublicMarketAdapter
    {
        public string Provider=>"BINANCE";
        public BrokerEnvironment Environment=>BrokerEnvironment.Paper;
        public int Calls {get; private set;}
        public Task<BrokerPublicMarketSnapshot> ReadSnapshotAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Calls++;
            return Task.FromResult(new BrokerPublicMarketSnapshot(Provider,Environment,DateTimeOffset.UtcNow,
                [new MarketPricePoint("BTCUSDT",10m)]));
        }
    }
}
