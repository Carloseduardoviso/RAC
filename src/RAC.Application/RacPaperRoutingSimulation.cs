namespace RAC.Application;

/// <summary>
/// In-memory integration rehearsal for explicitly fictional PAPER fixtures.
/// No runtime registration, adapter, account, network, database, or real order.
/// The receipt is a simulated reservation and observed fixture outcome only.
/// </summary>
public sealed class RacPaperRoutingSimulation
{
    public enum Side { Buy, Sell }
    public sealed record FixtureQuote(string Source,string Currency,long BidCents,long AskCents,
        long FeePerUnitCents,long SlippagePerUnitCents,int Depth,long CashCents,
        int Inventory,DateTimeOffset ObservedUtc);
    public sealed record Request(string Key,Side Side,int Quantity,bool SyntheticRiskAllows);
    public sealed record Receipt(string Key,string State,string? Source,int RequestedQuantity,
        long ReservedCashCents,int ReservedInventory,int FilledQuantity)
    {
        public bool RealExecutionEnabled => false;
    }
    public sealed record Balance(long AvailableCashCents,int AvailableInventory,int AvailableDepth);

    private sealed class Fixture(FixtureQuote quote)
    {
        public FixtureQuote Quote { get; } = quote;
        public long Cash = quote.CashCents;
        public int Inventory = quote.Inventory;
        public int Depth = quote.Depth;
    }
    private sealed class Entry(Request request,Receipt receipt,long unitNet=0)
    {
        public Request Request { get; } = request;
        public Receipt Receipt = receipt;
        public long UnitNet { get; } = unitNet;
    }
    private readonly object gate=new();
    private readonly Dictionary<string,Fixture> fixtures=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Entry> entries=new(StringComparer.Ordinal);

    public RacPaperRoutingSimulation(IReadOnlyList<FixtureQuote> quotes)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        if(quotes.Count>26)throw new ArgumentException("Too many fictional fixtures.");
        foreach(var quote in quotes)
        {
            if(quote is null||!SyntheticName(quote.Source)||string.IsNullOrWhiteSpace(quote.Currency)||
                quote.BidCents is <1 or >100_000_000||quote.AskCents<quote.BidCents||quote.AskCents>100_000_000||
                quote.FeePerUnitCents is <0 or >100_000_000||quote.SlippagePerUnitCents is <0 or >100_000_000||
                quote.Depth is <0 or >10_000||quote.CashCents is <0 or >100_000_000_000||
                quote.Inventory is <0 or >100_000||quote.ObservedUtc==default||
                !fixtures.TryAdd(quote.Source,new Fixture(quote)))
                throw new ArgumentException("Invalid fictional quote.");
        }
    }

    private static bool SyntheticName(string? value)=>value is {Length:9}&&
        value.StartsWith("EXEMPLO_",StringComparison.Ordinal)&&value[8] is >= 'A' and <= 'Z';
    private static bool ValidKey(string? key)=>key is {Length:>0 and <=64}&&
        key.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-');

    public Balance ReadBalance(string source)
    {
        lock(gate)
        {
            if(!fixtures.TryGetValue(source,out var row))throw new ArgumentException("Unknown fictional source.");
            return new(row.Cash,row.Inventory,row.Depth);
        }
    }

    public Receipt Reserve(Request request,DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        if(!ValidKey(request.Key)||!Enum.IsDefined(request.Side)||request.Quantity is <1 or >100||now==default)
            throw new ArgumentException("Invalid fictional request.");
        lock(gate)
        {
            if(entries.TryGetValue(request.Key,out var previous))
            {
                if(previous.Request!=request)throw new InvalidOperationException("Different payload for fixture key.");
                return previous.Receipt;
            }
            if(entries.Count>=4096)throw new InvalidOperationException("Fixture journal full.");
            Receipt Block(string state)
            {
                var blocked=new Receipt(request.Key,state,null,request.Quantity,0,0,0);
                entries.Add(request.Key,new Entry(request,blocked));
                return blocked;
            }
            if(!request.SyntheticRiskAllows)return Block("RISK_VETO");
            if(entries.Values.Any(x=>x.Receipt.State=="AMBIGUOUS"))return Block("UNRESOLVED_FIXTURE");
            var candidates=new List<(Fixture Fixture,long UnitNet)>();
            foreach(var row in fixtures.Values)
            {
                var quote=row.Quote;
                if(quote.Currency!="BRL"||quote.ObservedUtc>now||now-quote.ObservedUtc>TimeSpan.FromSeconds(60)||
                    row.Depth<request.Quantity)continue;
                // Bid/ask already contains the declared spread. Apply per-unit fictional costs once.
                var unit=request.Side==Side.Buy?quote.AskCents+quote.FeePerUnitCents+quote.SlippagePerUnitCents:
                    quote.BidCents-quote.FeePerUnitCents-quote.SlippagePerUnitCents;
                if(unit<=0||(request.Side==Side.Buy?row.Cash<unit*request.Quantity:row.Inventory<request.Quantity))
                    continue;
                candidates.Add((row,unit));
            }
            if(candidates.Count==0)return Block("NO_COMPARABLE_FIXTURE");
            var reference=request.Side==Side.Buy?candidates.Min(x=>x.UnitNet):candidates.Max(x=>x.UnitNet);
            var matches=candidates.Where(x=>x.UnitNet==reference).ToArray();
            if(matches.Length!=1)return Block("TIE_REVIEW_REQUIRED");
            var (selected,unitNet)=matches[0];
            var cash=request.Side==Side.Buy?unitNet*request.Quantity:0;
            var inventory=request.Side==Side.Sell?request.Quantity:0;
            selected.Cash-=cash;selected.Inventory-=inventory;selected.Depth-=request.Quantity;
            var receipt=new Receipt(request.Key,"RESERVED",selected.Quote.Source,request.Quantity,cash,inventory,0);
            entries.Add(request.Key,new Entry(request,receipt,unitNet));
            return receipt;
        }
    }

    // Only a fixture's explicitly confirmed terminal fill may release its reservation.
    // Null is unresolved; no new fictional route may be created until it is reconciled.
    public Receipt Reconcile(string key,int? confirmedFinalFill)
    {
        if(!ValidKey(key)||confirmedFinalFill is <0 or >100)throw new ArgumentException("Invalid fixture outcome.");
        lock(gate)
        {
            if(!entries.TryGetValue(key,out var entry)||entry.Receipt.Source is null||
                confirmedFinalFill>entry.Request.Quantity)throw new ArgumentException("Unknown or invalid fixture receipt.");
            var prior=entry.Receipt;
            if(prior.State is "FILLED_FINAL" or "PARTIAL_FINAL" or "CANCELLED_FINAL")
            {
                if(confirmedFinalFill!=prior.FilledQuantity)throw new InvalidOperationException("Conflicting terminal evidence.");
                return prior;
            }
            if(confirmedFinalFill is null)
            {
                entry.Receipt=prior with {State="AMBIGUOUS"};
                return entry.Receipt;
            }
            var filled=confirmedFinalFill.Value;
            var remainder=entry.Request.Quantity-filled;
            var row=fixtures[prior.Source];
            row.Depth+=remainder;
            if(entry.Request.Side==Side.Buy)
            {
                row.Cash+=entry.UnitNet*remainder;
                row.Inventory+=filled;
            }
            else
            {
                row.Inventory+=remainder;
                row.Cash+=entry.UnitNet*filled;
            }
            entry.Receipt=prior with {
                State=filled==0?"CANCELLED_FINAL":remainder==0?"FILLED_FINAL":"PARTIAL_FINAL",
                ReservedCashCents=0,ReservedInventory=0,FilledQuantity=filled};
            return entry.Receipt;
        }
    }
}