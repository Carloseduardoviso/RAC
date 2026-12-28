using RAC.Application;
using static RAC.Application.RacPaperRoutingSimulation;

namespace RAC.Tests;

public sealed class RacPaperRoutingSimulationTests
{
    private static readonly DateTimeOffset Now=new(2026,12,28,12,0,0,TimeSpan.Zero);
    private static FixtureQuote A => new("EXEMPLO_A","BRL",9900,10000,40,10,10,30000,10,Now.AddSeconds(-10));
    private static FixtureQuote B => new("EXEMPLO_B","BRL",9950,9990,60,10,10,30000,10,Now.AddSeconds(-10));
    private static Request Buy(string key="R1",int quantity=2,bool risk=true) => new(key,Side.Buy,quantity,risk);
    private static Request Sell(string key="S1",int quantity=2) => new(key,Side.Sell,quantity,true);

    [Fact]
    public void Cost_comparison_reserves_only_the_selected_fictional_source()
    {
        var sim=new RacPaperRoutingSimulation([A,B]);
        var r=sim.Reserve(Buy(),Now);
        Assert.Equal("RESERVED",r.State);
        Assert.Equal("EXEMPLO_A",r.Source);
        Assert.Equal(20100L,r.ReservedCashCents);
        Assert.Equal(9900L,sim.ReadBalance("EXEMPLO_A").AvailableCashCents);
        Assert.Equal(30000L,sim.ReadBalance("EXEMPLO_B").AvailableCashCents);
        Assert.False(r.RealExecutionEnabled);
    }

    [Fact]
    public void Repeat_is_idempotent_and_changed_payload_is_refused()
    {
        var sim=new RacPaperRoutingSimulation([A]);
        var request=Buy();
        var first=sim.Reserve(request,Now);
        Assert.Equal(first,sim.Reserve(request,Now.AddMinutes(1)));
        Assert.Throws<InvalidOperationException>(()=>sim.Reserve(Buy(quantity:1),Now));
        Assert.Equal(9900L,sim.ReadBalance("EXEMPLO_A").AvailableCashCents);
    }

    [Fact]
    public void Data_and_fictional_risk_gates_fail_closed()
    {
        foreach(var quote in new[]{A with {ObservedUtc=Now.AddSeconds(-61)},A with {ObservedUtc=Now.AddSeconds(1)},
            A with {Depth=1},A with {CashCents=0},A with {Currency="USD"}})
        {
            var sim=new RacPaperRoutingSimulation([quote]);
            Assert.Equal("NO_COMPARABLE_FIXTURE",sim.Reserve(Buy(),Now).State);
        }
        var risk=new RacPaperRoutingSimulation([A]);
        Assert.Equal("RISK_VETO",risk.Reserve(Buy(risk:false),Now).State);
        Assert.Equal(30000L,risk.ReadBalance("EXEMPLO_A").AvailableCashCents);
    }

    [Fact]
    public void Equal_totals_need_review_and_no_reservation()
    {
        var sim=new RacPaperRoutingSimulation([A,A with {Source="EXEMPLO_B"}]);
        Assert.Equal("TIE_REVIEW_REQUIRED",sim.Reserve(Buy(),Now).State);
        Assert.Equal(30000L,sim.ReadBalance("EXEMPLO_A").AvailableCashCents);
    }

    [Fact]
    public void Partial_fill_reconciles_and_releases_the_unfilled_reservation()
    {
        var sim=new RacPaperRoutingSimulation([A,B]);
        sim.Reserve(Buy(),Now);
        var r=sim.Reconcile("R1",1);
        Assert.Equal("PARTIAL_FINAL",r.State);
        Assert.Equal(1,r.FilledQuantity);
        Assert.Equal(19950L,sim.ReadBalance("EXEMPLO_A").AvailableCashCents);
        Assert.Equal(11,sim.ReadBalance("EXEMPLO_A").AvailableInventory);
        Assert.Equal(9,sim.ReadBalance("EXEMPLO_A").AvailableDepth);
        Assert.Equal(r,sim.Reconcile("R1",1));
        Assert.Throws<InvalidOperationException>(()=>sim.Reconcile("R1",2));
        Assert.Equal(19950L,sim.ReadBalance("EXEMPLO_A").AvailableCashCents);
    }

    [Fact]
    public void Ambiguous_outcome_keeps_reservation_and_prevents_fallback()
    {
        var sim=new RacPaperRoutingSimulation([A,B]);
        sim.Reserve(Buy(),Now);
        Assert.Equal("AMBIGUOUS",sim.Reconcile("R1",null).State);
        Assert.Equal(9900L,sim.ReadBalance("EXEMPLO_A").AvailableCashCents);
        Assert.Equal("UNRESOLVED_FIXTURE",sim.Reserve(Buy("R2"),Now).State);
        Assert.Equal(30000L,sim.ReadBalance("EXEMPLO_B").AvailableCashCents);
        Assert.Equal("CANCELLED_FINAL",sim.Reconcile("R1",0).State);
        Assert.Equal(30000L,sim.ReadBalance("EXEMPLO_A").AvailableCashCents);
    }

    [Fact]
    public void Sell_reserves_inventory_and_credits_only_confirmed_quantity()
    {
        var sim=new RacPaperRoutingSimulation([A,B]);
        var reservation=sim.Reserve(Sell(),Now);
        Assert.Equal("EXEMPLO_B",reservation.Source);
        Assert.Equal(2,reservation.ReservedInventory);
        Assert.Equal(8,sim.ReadBalance("EXEMPLO_B").AvailableInventory);
        var result=sim.Reconcile("S1",2);
        Assert.Equal("FILLED_FINAL",result.State);
        Assert.Equal(49760L,sim.ReadBalance("EXEMPLO_B").AvailableCashCents);
        Assert.Equal(8,sim.ReadBalance("EXEMPLO_B").AvailableInventory);
        Assert.False(result.RealExecutionEnabled);
    }

    [Fact]
    public async Task Concurrent_fictional_requests_cannot_double_reserve_cash()
    {
        var sim=new RacPaperRoutingSimulation([A with {CashCents=20100}]);
        var results=await Task.WhenAll(Enumerable.Range(0,8).Select(i=>Task.Run(()=>sim.Reserve(Buy("P"+i),Now))));
        Assert.Single(results,x=>x.State=="RESERVED");
        Assert.Equal(0L,sim.ReadBalance("EXEMPLO_A").AvailableCashCents);
    }

    [Fact]
    public void Only_explicitly_fictional_source_ids_and_bounded_requests_are_accepted()
    {
        Assert.Throws<ArgumentException>(()=>new RacPaperRoutingSimulation([A with {Source="REAL_PROVIDER"}]));
        var sim=new RacPaperRoutingSimulation([A]);
        Assert.Throws<ArgumentException>(()=>sim.Reserve(Buy(quantity:0),Now));
        Assert.Throws<ArgumentException>(()=>sim.Reconcile("R1",3));
    }
}