using RAC.Application;
namespace RAC.Tests;
public sealed class RacSyntheticPortfolioBenchmarkTests
{
    private static readonly DateTimeOffset Start=new(2027,1,1,0,0,0,TimeSpan.Zero), End=Start.AddDays(5);
    private static readonly string H=new('A',64);
    private static RacSyntheticPortfolioBenchmark.Member[] Roster()=>[
        new("champion","CHAMPION"),new("challenger","CHALLENGER"),new("cash","BENCHMARK")];
    private static RacSyntheticPortfolioBenchmark.Plan Plan()=>RacSyntheticPortfolioBenchmark.Freeze("SYNTHETIC_ONLY",
        Start.AddDays(-1),Start,End,100m,.01m,Roster());
    private static RacSyntheticPortfolioBenchmark.Fill Buy(long id=1,DateTimeOffset? at=null,decimal quantity=1m,decimal price=10m)=>
        new(id,"BTCUSDT","BUY",quantity,price,decimal.Round(quantity*price*.01m,2),null,at??Start.AddHours(1),
            at??Start.AddHours(1),at??Start.AddHours(1),H);
    private static RacSyntheticPortfolioBenchmark.Fill Sell()=>new(2,"BTCUSDT","SELL",1m,12m,.12m,1.78m,
        Start.AddDays(2),Start.AddDays(3),Start.AddDays(2),H);
    private static RacSyntheticPortfolioBenchmark.Portfolio[] Portfolios(RacSyntheticPortfolioBenchmark.Plan plan)=>[
        new("champion",plan.PlanSha256,[Buy(),Sell()],[]),
        new("challenger",plan.PlanSha256,[Buy()],[new("BTCUSDT",1m,10m,.10m)]),
        new("cash",plan.PlanSha256,[],[])];
    private static RacSyntheticPortfolioBenchmark.Mark[] Marks()=>[new("BTCUSDT",11m,End.AddMinutes(-1),End,H)];
    private static void Safe(RacSyntheticPortfolioBenchmark.Report report)
    {
        Assert.False(report.TradingAuthorized); Assert.False(report.PromotionAuthorized); Assert.False(report.RealBalancesVerified);
        Assert.False(report.StrategyValidated); Assert.False(report.RecommendationProvided); Assert.False(report.IndependentEvidenceAuthenticated); Assert.False(report.RiskChangeAuthorized); Assert.False(report.TransferAuthorized);
    }
    [Fact]public void Same_frozen_roster_and_costs_reconcile_net_equity_and_cash_benchmark()
    {
        var p=Plan();var r=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,Portfolios(p),Marks());
        Assert.Equal("DECLARED_BENCHMARK_ONLY",r.Status); Assert.Equal(3,r.Rows.Count);
        var champion=r.Rows.Single(x=>x.Id=="champion"); Assert.Equal(101.78m,champion.EquityBrl);
        Assert.Equal(1.78m,champion.NetReturnPct); Assert.Equal(1.78m,champion.DeltaAgainstBenchmarkPct);
        var challenger=r.Rows.Single(x=>x.Id=="challenger");
        Assert.Equal(89.9m,challenger.SettledCashBrl); Assert.Equal(100.9m,challenger.EquityBrl);
        Assert.Equal(.9m,challenger.NetReturnPct); Assert.Equal(0m,r.Rows.Single(x=>x.Id=="cash").NetReturnPct);
        Assert.True(r.IndependentFamilyReviewRequired); Safe(r);
    }
    [Fact]public void Incomplete_roster_or_different_plan_withholds_entire_comparison()
    {
        var p=Plan(); var rows=Portfolios(p);
        var missing=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows.Skip(1).ToArray(),Marks());
        Assert.Equal("SYNTHETIC_BENCHMARK_ABSTAIN",missing.Status);Assert.Contains("ROSTER_INCOMPLETE",missing.Findings);Assert.Empty(missing.Rows);
        rows[0]=rows[0] with{PlanSha256=H};
        var mixed=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        Assert.Contains("PORTFOLIO_COMMITMENT_MISMATCH",mixed.Findings);Assert.Empty(mixed.Rows); Safe(mixed);
    }
    [Fact]public void Settlement_keeps_receivable_separate_from_settled_cash()
    {
        var p=Plan();var rows=Portfolios(p);
        rows[0]=rows[0] with{Fills=[Buy(), Sell() with{SettledUtc=End.AddHours(1)}]};
        var r=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        var row=r.Rows.Single(x=>x.Id=="champion");Assert.Equal(89.9m,row.SettledCashBrl);
        Assert.Equal(11.88m,row.PendingReceivablesBrl);Assert.Equal(101.78m,row.EquityBrl);Safe(r);
    }
    [Fact]public void Unsettled_sale_cannot_fund_a_later_purchase()
    {
        var p=Plan();var rows=Portfolios(p);
        rows[0]=rows[0] with{Fills=[Buy(),Sell() with{SettledUtc=End},Buy(3,Start.AddDays(2).AddMinutes(5),1m,95m)],
            Positions=[new("BTCUSDT",1m,95m,.95m)]};
        var r=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        Assert.Contains("INSUFFICIENT_SETTLED_CASH",r.Findings);Assert.Empty(r.Rows);Safe(r);
    }
    [Fact]public void Fee_mismatch_or_ledger_mismatch_abstains()
    {
        var p=Plan();var rows=Portfolios(p);rows[0]=rows[0] with{Fills=[Buy(),Sell() with{FeeBrl=0m}]};
        var badFee=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        Assert.Contains("INVALID_FILL_DECLARATION",badFee.Findings);Assert.Empty(badFee.Rows);
        rows=Portfolios(p);rows[0]=rows[0] with{Fills=[Buy(),Sell() with{RealizedPnlBrl=2m}]};
        var badLedger=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        Assert.Contains("LEDGER_NOT_RECONCILED",badLedger.Findings);Assert.Empty(badLedger.Rows);
    }
    [Fact]public void Declared_realized_pnl_requires_exact_reconciliation()
    {
        var p=Plan();var rows=Portfolios(p);
        rows[0]=rows[0] with { Fills=[Buy(),Sell() with { RealizedPnlBrl=1.79m }] };
        var r=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        Assert.Contains("LEDGER_NOT_RECONCILED",r.Findings);Assert.Empty(r.Rows);Safe(r);
    }
    [Fact]public void Sale_evidence_unavailable_at_later_purchase_cannot_fund_it()
    {
        var p=Plan();var rows=Portfolios(p);
        rows[0]=rows[0] with { Fills=[Buy(),Sell() with { SettledUtc=Start.AddDays(2),AvailableUtc=Start.AddDays(3) },
            Buy(3,Start.AddDays(2).AddMinutes(5),1m,95m)],Positions=[new("BTCUSDT",1m,95m,.95m)] };
        var r=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        Assert.Contains("INSUFFICIENT_SETTLED_CASH",r.Findings);Assert.Empty(r.Rows);Safe(r);
    }
    [Fact]public void Sell_cannot_depend_on_entry_evidence_unavailable_at_exit()
    {
        var p=Plan();var rows=Portfolios(p);
        rows[0]=rows[0] with { Fills=[Buy() with { AvailableUtc=Start.AddDays(3) },Sell()] };
        var r=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        Assert.Contains("LEDGER_NOT_RECONCILED",r.Findings);Assert.Empty(r.Rows);Safe(r);
    }
    [Fact]public void Common_mark_must_be_fresh_and_available_by_close()
    {
        var p=Plan();var rows=Portfolios(p);
        foreach(var mark in new[]{Marks()[0] with{ObservedUtc=End.AddDays(-2)},Marks()[0] with{AvailableUtc=End.AddSeconds(1)}})
        {
            var r=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End.AddDays(1),rows,[mark]);
            Assert.Contains("MARK_EVIDENCE_INCOMPLETE",r.Findings);Assert.Empty(r.Rows);
        }
    }
    [Fact]public void Future_fill_and_benchmark_trade_do_not_sneak_into_comparison()
    {
        var p=Plan();var rows=Portfolios(p);
        rows[0]=rows[0] with{Fills=[Buy(),Sell() with{AvailableUtc=End.AddSeconds(1)}]};
        var f=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        Assert.Contains("INVALID_FILL_DECLARATION",f.Findings);Assert.Empty(f.Rows);
        rows=Portfolios(p);rows[2]=rows[2] with{Fills=[Buy()],Positions=[new("BTCUSDT",1m,10m,.10m)]};
        var b=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        Assert.Contains("BENCHMARK_MUST_REMAIN_CASH",b.Findings);Assert.Empty(b.Rows);
    }
    [Fact]public void Plan_cannot_be_mutated_or_created_after_window_open()
    {
        var p=Plan();
        Assert.Throws<ArgumentException>(()=>RacSyntheticPortfolioBenchmark.Evaluate(p with{InitialCapitalBrl=200m},p.PlanSha256,End,Portfolios(p),Marks()));
        Assert.Throws<ArgumentException>(()=>RacSyntheticPortfolioBenchmark.Freeze("SYNTHETIC_ONLY",Start,Start,End,100m,.01m,Roster()));
        Assert.Throws<ArgumentException>(()=>RacSyntheticPortfolioBenchmark.Freeze("LIVE",Start.AddDays(-1),Start,End,100m,.01m,Roster()));
    }
    [Fact]public void Commit_and_result_digest_are_invariant_to_roster_and_input_order()
    {
        var p=Plan();var p2=RacSyntheticPortfolioBenchmark.Freeze("SYNTHETIC_ONLY",Start.AddDays(-1),Start,End,100m,.01m,Roster().Reverse().ToArray());
        Assert.Equal(p.PlanSha256,p2.PlanSha256);
        var rows=Portfolios(p);var a=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,rows,Marks());
        var reversed=rows.Reverse().Select(x=>x with{Fills=x.Fills.Reverse().ToArray()}).ToArray();
        var b=RacSyntheticPortfolioBenchmark.Evaluate(p,p.PlanSha256,End,reversed,Marks());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
    }
}
