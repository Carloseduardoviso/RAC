using System.Runtime.InteropServices;
using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacPaperRoutingSimulation;

// Deliberately no parameters, configuration, adapters, credentials, or I/O
// besides this process's report. All values and identities are invented.
if(args.Length!=0)
{
    Console.Error.WriteLine("Fictional rehearsal does not accept arguments.");
    return 2;
}
var now=new DateTimeOffset(2026,12,28,12,0,0,TimeSpan.Zero);
var a=new FixtureQuote("EXEMPLO_A","BRL",9900,10000,40,10,10,30000,10,now.AddSeconds(-10));
var b=new FixtureQuote("EXEMPLO_B","BRL",9950,9990,60,10,10,30000,10,now.AddSeconds(-10));
var results=new List<(string Name,bool Passed)>();
Request Buy(string key="R1",int qty=2,bool risk=true)=>new(key,Side.Buy,qty,risk);
void Check(string name,Func<bool> test)
{
    bool passed;
    try { passed=test(); } catch { passed=false; }
    results.Add((name,passed));
}
bool Conflict(Action action)
{
    try { action();return false; } catch(InvalidOperationException) { return true; }
}

Check("buy_partial_conservation",()=>{
    var s=new RacPaperRoutingSimulation([a,b]);
    var r=s.Reserve(Buy(),now);
    var partial=s.Reconcile("R1",1);
    return r.Source=="EXEMPLO_A"&&r.ReservedCashCents==20100&&partial.State=="PARTIAL_FINAL"&&
        partial.FilledQuantity==1&&s.ReadBalance("EXEMPLO_A")==new Balance(19950,11,9)&&
        s.ReadBalance("EXEMPLO_B")==new Balance(30000,10,10)&&!partial.RealExecutionEnabled;
});
Check("sell_confirmed_conservation",()=>{
    var s=new RacPaperRoutingSimulation([a,b]);
    var r=s.Reserve(new Request("S1",Side.Sell,2,true),now);
    var final=s.Reconcile("S1",2);
    return r.Source=="EXEMPLO_B"&&r.ReservedInventory==2&&final.State=="FILLED_FINAL"&&
        s.ReadBalance("EXEMPLO_B")==new Balance(49760,8,8)&&!final.RealExecutionEnabled;
});
Check("duplicate_and_conflict",()=>{
    var s=new RacPaperRoutingSimulation([a]);
    var request=Buy();var first=s.Reserve(request,now);
    var same=s.Reserve(request,now.AddSeconds(61));
    var rejected=Conflict(()=>s.Reserve(Buy(qty:1),now));
    var final=s.Reconcile("R1",1);
    return first==same&&rejected&&final==s.Reconcile("R1",1)&&
        Conflict(()=>s.Reconcile("R1",2))&&s.ReadBalance("EXEMPLO_A")==new Balance(19950,11,9);
});
Check("ambiguous_no_fallback_then_cancel",()=>{
    var s=new RacPaperRoutingSimulation([a,b]);s.Reserve(Buy(),now);
    var uncertain=s.Reconcile("R1",null);
    var blocked=s.Reserve(Buy("R2"),now);
    var held=s.ReadBalance("EXEMPLO_A")==new Balance(9900,10,8);
    var cancelled=s.Reconcile("R1",0);
    return uncertain.State=="AMBIGUOUS"&&blocked.State=="UNRESOLVED_FIXTURE"&&held&&
        cancelled.State=="CANCELLED_FINAL"&&s.ReadBalance("EXEMPLO_A")==new Balance(30000,10,10)&&
        s.ReadBalance("EXEMPLO_B")==new Balance(30000,10,10);
});
Check("unavailable_fixtures",()=>{
    foreach(var q in new[]{a with {ObservedUtc=now.AddSeconds(-61)},a with {ObservedUtc=now.AddSeconds(1)},
        a with {Depth=1},a with {CashCents=0},a with {Currency="USD"}})
    {
        var s=new RacPaperRoutingSimulation([q]);
        if(s.Reserve(Buy(),now).State!="NO_COMPARABLE_FIXTURE")return false;
    }
    var inventory=new RacPaperRoutingSimulation([a with {Inventory=1}]);
    return inventory.Reserve(new Request("S1",Side.Sell,2,true),now).State=="NO_COMPARABLE_FIXTURE";
});
Check("tie_and_risk_veto",()=>{
    var tie=new RacPaperRoutingSimulation([a,a with {Source="EXEMPLO_B"}]);
    var risk=new RacPaperRoutingSimulation([a]);
    return tie.Reserve(Buy(),now).State=="TIE_REVIEW_REQUIRED"&&
        risk.Reserve(Buy(risk:false),now).State=="RISK_VETO"&&
        tie.ReadBalance("EXEMPLO_A")==new Balance(30000,10,10)&&
        risk.ReadBalance("EXEMPLO_A")==new Balance(30000,10,10);
});
Check("concurrent_reservation",()=>{
    var s=new RacPaperRoutingSimulation([a with {CashCents=20100}]);
    var receipts=Task.WhenAll(Enumerable.Range(0,8).Select(i=>Task.Run(()=>s.Reserve(Buy("P"+i),now)))).GetAwaiter().GetResult();
    return receipts.Count(x=>x.State=="RESERVED")==1&&s.ReadBalance("EXEMPLO_A").AvailableCashCents==0&&
        receipts.All(x=>!x.RealExecutionEnabled);
});
Check("fresh_fixture_no_persistence",()=>{
    var first=new RacPaperRoutingSimulation([a]);first.Reserve(Buy(),now);
    var fresh=new RacPaperRoutingSimulation([a]);
    return fresh.ReadBalance("EXEMPLO_A")==new Balance(30000,10,10);
});
Console.WriteLine(JsonSerializer.Serialize(new {
    mode="FICTIONAL_PAPER_REHEARSAL",platform=RuntimeInformation.IsOSPlatform(OSPlatform.Windows)?"WINDOWS":
        RuntimeInformation.IsOSPlatform(OSPlatform.Linux)?"LINUX":"OTHER",
    passed=results.Count(x=>x.Passed),total=results.Count,
    evidence=results.Select(x=>new {name=x.Name,passed=x.Passed}),
    operationalAcceptance=false,realExecutionEnabled=false
}));
return results.All(x=>x.Passed)?0:1;