using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

/// <summary>Offline comparison of declared virtual ledgers with common closing marks and a cash baseline.
/// It does not simulate execution, select a strategy, place an order or verify custody.</summary>
public static class RacSyntheticPortfolioBenchmark
{
    public sealed record Member(string Id,string Role);
    public sealed record Plan(string Mode,DateTimeOffset FrozenUtc,DateTimeOffset StartUtc,DateTimeOffset EndUtc,
        decimal InitialCapitalBrl,decimal FeeRate,IReadOnlyList<Member> Roster,string PlanSha256);
    public sealed record Fill(long Id,string Symbol,string Side,decimal Quantity,decimal PriceBrl,decimal FeeBrl,
        decimal? RealizedPnlBrl,DateTimeOffset ExecutedUtc,DateTimeOffset SettledUtc,DateTimeOffset AvailableUtc,string EvidenceSha256);
    public sealed record Position(string Symbol,decimal Quantity,decimal EntryPriceBrl,decimal EntryFeeBrl);
    public sealed record Portfolio(string Id,string PlanSha256,IReadOnlyList<Fill> Fills,IReadOnlyList<Position> Positions);
    public sealed record Mark(string Symbol,decimal PriceBrl,DateTimeOffset ObservedUtc,DateTimeOffset AvailableUtc,string EvidenceSha256);
    public sealed record Row(string Id,string Role,decimal SettledCashBrl,decimal PendingReceivablesBrl,decimal EquityBrl,
        decimal NetReturnPct,decimal DeltaAgainstBenchmarkPct);
    public sealed record Report(string Status,IReadOnlyList<Row> Rows,IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool TradingAuthorized=>false;
        public bool PromotionAuthorized=>false;
        public bool RealBalancesVerified=>false;
        public bool StrategyValidated=>false;
        public bool RecommendationProvided=>false;
        public bool IndependentEvidenceAuthenticated=>false;
        public bool IndependentFamilyReviewRequired=>true;
        public bool RiskChangeAuthorized=>false;
        public bool TransferAuthorized=>false;
    }

    public static Plan Freeze(string mode,DateTimeOffset frozen,DateTimeOffset start,DateTimeOffset end,
        decimal initial,decimal feeRate,IReadOnlyList<Member> roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        if(mode!="SYNTHETIC_ONLY"||frozen==default||frozen>=start||start>=end||end-start>TimeSpan.FromDays(366)||
            initial is <1m or >1_000_000_000m||feeRate is <0m or >.05m||roster.Count is <3 or >16)
            throw new ArgumentException("Invalid virtual benchmark boundary.");
        var members=roster.ToArray();
        if(members.Any(x=>x is null||!RacTreasuryPlanning.ValidId(x.Id)||x.Role is not ("CHAMPION" or "CHALLENGER" or "BENCHMARK"))||
            members.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=members.Length||
            members.Count(x=>x.Role=="CHAMPION")!=1||members.Count(x=>x.Role=="BENCHMARK")!=1||
            members.Count(x=>x.Role=="CHALLENGER")<1)
            throw new ArgumentException("Invalid virtual benchmark roster.");
        members=members.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        frozen=frozen.ToUniversalTime();start=start.ToUniversalTime();end=end.ToUniversalTime();
        var hash=Hash(new{Schema="RAC_SYNTHETIC_PORTFOLIO_BENCHMARK_PLAN_V1",Mode=mode,FrozenUtc=frozen,StartUtc=start,
            EndUtc=end,InitialCapitalBrl=Number(initial),FeeRate=Number(feeRate),Roster=members});
        return new(mode,frozen,start,end,initial,feeRate,Array.AsReadOnly(members),hash);
    }

    public static Report Evaluate(Plan plan,string expectedPlanSha256,DateTimeOffset asOf,IReadOnlyList<Portfolio> portfolios,
        IReadOnlyList<Mark> marks)
    {
        ArgumentNullException.ThrowIfNull(plan);ArgumentNullException.ThrowIfNull(portfolios);ArgumentNullException.ThrowIfNull(marks);
        var verified=Freeze(plan.Mode,plan.FrozenUtc,plan.StartUtc,plan.EndUtc,plan.InitialCapitalBrl,plan.FeeRate,plan.Roster);
        if(!Digest(expectedPlanSha256)||verified.PlanSha256!=plan.PlanSha256||verified.PlanSha256!=expectedPlanSha256||
            asOf==default||portfolios.Count>16||marks.Count>64)
            throw new ArgumentException("Virtual benchmark commitment or capacity mismatch.");
        asOf=asOf.ToUniversalTime();
        var findings=new SortedSet<string>(StringComparer.Ordinal);
        var rows=new List<Row>();
        var evidence=new List<object>();
        var knownMarks=new List<Mark>();
        Report Finish()
        {
            var orderedFindings=findings.ToArray();
            var valid=orderedFindings.Length==0;
            var ordered=Array.Empty<Row>();
            if(valid)
            {
                var baseline=rows.Single(r=>r.Role=="BENCHMARK").NetReturnPct;
                ordered=rows.Select(r=>r with{DeltaAgainstBenchmarkPct=r.NetReturnPct-baseline})
                    .OrderBy(r=>r.Id,StringComparer.Ordinal).ToArray();
            }
            var hash=Hash(new {Schema="RAC_SYNTHETIC_PORTFOLIO_BENCHMARK_V1",PlanSha256=verified.PlanSha256,
                AsOfUtc=asOf,Marks=knownMarks.OrderBy(m=>m.Symbol,StringComparer.Ordinal).Select(m=>new{
                    m.Symbol,PriceBrl=Number(m.PriceBrl),m.ObservedUtc,m.AvailableUtc,m.EvidenceSha256}),
                Evidence=evidence,Rows=ordered.Select(r=>new{r.Id,r.Role,SettledCashBrl=Number(r.SettledCashBrl),
                    PendingReceivablesBrl=Number(r.PendingReceivablesBrl),EquityBrl=Number(r.EquityBrl),
                    NetReturnPct=Number(r.NetReturnPct),DeltaAgainstBenchmarkPct=Number(r.DeltaAgainstBenchmarkPct)}),
                Findings=orderedFindings});
            return new(valid?"DECLARED_BENCHMARK_ONLY":"SYNTHETIC_BENCHMARK_ABSTAIN",Array.AsReadOnly(ordered),
                Array.AsReadOnly(orderedFindings),hash);
        }
        if(asOf<verified.EndUtc){findings.Add("WINDOW_NOT_COMPLETE");return Finish();}
        var candidates=portfolios.ToArray();
        var rosterIds=verified.Roster.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
        if(candidates.Any(x=>x is null||!rosterIds.Contains(x.Id))||
            candidates.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=candidates.Length||
            candidates.Length!=verified.Roster.Count)
        {findings.Add("ROSTER_INCOMPLETE");return Finish();}
        if(candidates.Any(x=>x.Fills is null||x.Positions is null||x.Fills.Count>2000||
            x.Positions.Count>RacMarketSymbols.Supported.Length)||candidates.Sum(x=>x.Fills.Count)>10000)
            throw new ArgumentException("Synthetic portfolio inventory capacity exceeded.");
        foreach(var mark in marks)
        {
            if(mark is null||!RacMarketSymbols.IsSupported(mark.Symbol)||mark.PriceBrl is <=0m or >1_000_000_000m||
                mark.ObservedUtc==default||mark.AvailableUtc<mark.ObservedUtc||mark.AvailableUtc>verified.EndUtc||
                verified.EndUtc-mark.ObservedUtc>TimeSpan.FromHours(1)||!Digest(mark.EvidenceSha256))
            {findings.Add("MARK_EVIDENCE_INCOMPLETE");continue;}
            knownMarks.Add(mark with {ObservedUtc=mark.ObservedUtc.ToUniversalTime(),AvailableUtc=mark.AvailableUtc.ToUniversalTime()});
        }
        if(knownMarks.GroupBy(x=>x.Symbol,StringComparer.Ordinal).Any(g=>g.Count()!=1))
        {findings.Add("MARK_EVIDENCE_INCOMPLETE");return Finish();}
        var byMark=knownMarks.ToDictionary(x=>x.Symbol,StringComparer.Ordinal);
        foreach(var candidate in candidates.OrderBy(x=>x.Id,StringComparer.Ordinal))
        {
            var role=verified.Roster.Single(x=>x.Id==candidate.Id).Role;
            if(candidate.PlanSha256!=verified.PlanSha256){findings.Add("PORTFOLIO_COMMITMENT_MISMATCH");continue;}
            var fills=candidate.Fills.ToArray();
            var positions=candidate.Positions.ToArray();
            if(role=="BENCHMARK"&&(fills.Length!=0||positions.Length!=0))
            {findings.Add("BENCHMARK_MUST_REMAIN_CASH");continue;}
            if(fills.Any(f=>f is null||f.Id<=0||!RacMarketSymbols.IsSupported(f.Symbol)||
                f.Side is not ("BUY" or "SELL")||f.Quantity is <=0m or >1_000_000m||f.PriceBrl is <=0m or >1_000_000_000m||
                f.FeeBrl!=decimal.Round(f.Quantity*f.PriceBrl*verified.FeeRate,2,MidpointRounding.ToEven)||
                f.ExecutedUtc<verified.StartUtc||f.ExecutedUtc>=verified.EndUtc||
                f.AvailableUtc<f.ExecutedUtc||f.AvailableUtc>verified.EndUtc||
                f.SettledUtc<f.ExecutedUtc||f.SettledUtc-f.ExecutedUtc>TimeSpan.FromDays(7)||
                (f.Side=="BUY"&&f.SettledUtc!=f.ExecutedUtc)||!Digest(f.EvidenceSha256)))
            {findings.Add("INVALID_FILL_DECLARATION");continue;}
            fills=fills.OrderBy(x=>x.Id).ToArray();
            if(fills.Select(x=>x.Id).Distinct().Count()!=fills.Length||
                fills.Skip(1).Where((f,i)=>f.ExecutedUtc<=fills[i].ExecutedUtc).Any())
            {findings.Add("INVALID_FILL_DECLARATION");continue;}
            if(positions.Any(p=>p is null||!RacMarketSymbols.IsSupported(p.Symbol)||
                p.Quantity is <=0m or >1_000_000m||p.EntryPriceBrl is <=0m or >1_000_000_000m||
                p.EntryFeeBrl<0m))
            {findings.Add("LEDGER_NOT_RECONCILED");continue;}
            if(positions.Any(p=>!byMark.ContainsKey(p.Symbol)))
            {findings.Add("MARK_EVIDENCE_INCOMPLETE");continue;}
            var ledger=PaperLedgerAssessment.Evaluate(fills.Select(f=>new PaperFill {
                Id=f.Id,Symbol=f.Symbol,Side=f.Side,Reason="SYNTHETIC_DECLARATION",Quantity=f.Quantity,PriceBrl=f.PriceBrl,
                FeeBrl=f.FeeBrl,RealizedPnlBrl=f.RealizedPnlBrl,ExecutedUtc=f.ExecutedUtc,SignalClosedUtc=f.ExecutedUtc
            }).ToArray(),positions.Select((p,i)=>new PaperPosition {
                Id=i+1,Symbol=p.Symbol,Quantity=p.Quantity,EntryPriceBrl=p.EntryPriceBrl,EntryFeeBrl=p.EntryFeeBrl,
                LastPriceBrl=byMark[p.Symbol].PriceBrl
            }).ToArray());
            if(ledger.Status is not ("RECONCILED_CLOSED_TRADES" or "NO_CLOSED_TRADES"))
            {findings.Add("LEDGER_NOT_RECONCILED");continue;}
            // Shared persisted PAPER ledger allows one cent storage tolerance. Here all
            // amounts are declared decimals, so require exact arithmetic and available entry evidence.
            var entries=new Dictionary<string,Fill>(StringComparer.Ordinal);
            var exact=true;
            foreach(var f in fills)
            {
                if(f.Side=="BUY"){entries.Add(f.Symbol,f);continue;}
                var entry=entries[f.Symbol];
                entries.Remove(f.Symbol);
                if(entry.AvailableUtc>f.ExecutedUtc ||
                    f.RealizedPnlBrl!=f.Quantity*f.PriceBrl-entry.Quantity*entry.PriceBrl-entry.FeeBrl-f.FeeBrl)
                {exact=false;break;}
            }
            if(!exact){findings.Add("LEDGER_NOT_RECONCILED");continue;}
            var cash=verified.InitialCapitalBrl;
            var pending=new List<(DateTimeOffset Due,decimal Amount)>();
            var insufficient=false;
            void Release(DateTimeOffset cutoff)
            {
                for(int i=pending.Count-1;i>=0;i--)
                {
                    if(pending[i].Due>cutoff)continue;
                    cash+=pending[i].Amount;pending.RemoveAt(i);
                }
            }
            foreach(var f in fills)
            {
                Release(f.ExecutedUtc);
                if(f.Side=="BUY")
                {
                    var cost=f.Quantity*f.PriceBrl+f.FeeBrl;
                    if(cost>cash){insufficient=true;break;}
                    cash-=cost;
                }
                else pending.Add((f.SettledUtc>=f.AvailableUtc?f.SettledUtc:f.AvailableUtc,f.Quantity*f.PriceBrl-f.FeeBrl));
            }
            if(insufficient){findings.Add("INSUFFICIENT_SETTLED_CASH");continue;}
            Release(verified.EndUtc);
            var receivable=pending.Sum(x=>x.Amount);
            var equity=cash+receivable+positions.Sum(p=>p.Quantity*byMark[p.Symbol].PriceBrl);
            var net=(equity-verified.InitialCapitalBrl)/verified.InitialCapitalBrl*100m;
            rows.Add(new(candidate.Id,role,cash,receivable,equity,net,0m));
            evidence.Add(new {candidate.Id,
                Fills=fills.Select(f=>new{f.Id,f.Symbol,f.Side,Quantity=Number(f.Quantity),PriceBrl=Number(f.PriceBrl),
                    FeeBrl=Number(f.FeeBrl),RealizedPnlBrl=f.RealizedPnlBrl is decimal pnl?Number(pnl):null,
                    ExecutedUtc=f.ExecutedUtc.ToUniversalTime(),SettledUtc=f.SettledUtc.ToUniversalTime(),
                    AvailableUtc=f.AvailableUtc.ToUniversalTime(),f.EvidenceSha256}),
                Positions=positions.OrderBy(x=>x.Symbol,StringComparer.Ordinal).Select(p=>new{p.Symbol,
                    Quantity=Number(p.Quantity),EntryPriceBrl=Number(p.EntryPriceBrl),EntryFeeBrl=Number(p.EntryFeeBrl)})});
        }
        return Finish();
    }
    private static string Number(decimal x)=>x.ToString("G29",CultureInfo.InvariantCulture);
    private static bool Digest(string? x)=>x is {Length:64}&&x.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
