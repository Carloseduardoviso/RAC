using RAC.Application;
using static RAC.Application.RacFundamentalPanelAudit;

namespace RAC.Tests;

public sealed class RacFundamentalFactorResearchTests
{
    private static readonly DateTimeOffset Cutoff=new(2026,6,30,12,0,0,TimeSpan.Zero);
    private static readonly DateOnly Current=new(2025,12,31),Prior=new(2024,12,31);
    private static readonly string Proof=new('A',64);
    private static readonly RacInstrumentIdentity A=new("B3","SYNTHA3",RacAssetClass.Equity,"BRL",null);
    private static readonly RacInstrumentIdentity B=new("B3","SYNTHB3",RacAssetClass.Equity,"BRL",null);
    private static readonly PanelRequest Request=new(Cutoff,Cutoff.AddDays(-150),Current,TimeSpan.FromDays(30),540,[A,B]);
    private static RacInstrumentRevision Instrument(RacInstrumentIdentity id)=>new(id,1,"fixture_catalog",Proof,
        Cutoff.AddDays(-2),Cutoff.AddDays(-1),Cutoff.AddDays(-20),null,"fixture_calendar",2,0,.01m,1m,2);
    private static StatementRevision Filing(RacInstrumentIdentity id,DateOnly end)
    {
        var published=new DateTimeOffset(end.AddDays(60).ToDateTime(TimeOnly.MinValue),TimeSpan.Zero);
        return new(id,end.AddYears(-1).AddDays(1),end,1,"fixture_filing",Proof,published,published.AddDays(1),
            "BRL",MonetaryScale.Units,AccountingBasis.IfrsConsolidated,100m,10m,40m,10m,2m);
    }
    private static StatementRevision[] Filings =>
    [
        Filing(A,Current) with {Revenue=120m,NetIncome=12m,BookEquity=60m,OperatingCashFlow=18m,DividendsPaid=3m},
        Filing(A,Prior),
        Filing(B,Current) with {NetIncome=-10m,BookEquity=-5m,OperatingCashFlow=-4m,DividendsPaid=0m},
        Filing(B,Prior) with {DividendsPaid=0m}
    ];
    private static RacFundamentalFactorResearch.Report Report(IReadOnlyList<StatementRevision> statements)=>
        RacFundamentalFactorResearch.Build(Request,[Instrument(A),Instrument(B)],statements);
    private static RacFundamentalFactorResearch.Metric M(RacFundamentalFactorResearch.Row row,string code)=>
        Assert.Single(row.Metrics,m=>m.Code==code);

    [Fact]
    public void Declared_fundamental_ratios_have_known_dimensionless_values_without_authorization()
    {
        var r=Report(Filings);
        var a=Assert.Single(r.Rows,x=>x.Identity==A);
        Assert.Equal("DECLARED_FACTOR_DIAGNOSTICS",r.Status);
        Assert.Equal(2,r.ExpectedCount);
        Assert.True(r.AllComparable);
        Assert.Equal(.2m,M(a,"REVENUE_GROWTH").Value);
        Assert.Equal(.1m,M(a,"NET_MARGIN").Value);
        Assert.Equal(.15m,M(a,"OPERATING_CASHFLOW_MARGIN").Value);
        Assert.Equal(.24m,M(a,"RETURN_ON_AVERAGE_BOOK_EQUITY").Value);
        Assert.Equal(1.5m,M(a,"CASH_CONVERSION").Value);
        Assert.Equal(.5m,M(a,"DIVIDEND_GROWTH").Value);
        Assert.Equal(.25m,M(a,"DIVIDEND_PAYOUT").Value);
        Assert.All(a.Metrics,x=>Assert.Equal("DECLARED_RATIO",x.Status));
        Assert.False(r.ValueEvaluated);
        Assert.False(r.MarketPerformanceEvaluated);
        Assert.False(r.RankingAuthorized);
        Assert.False(r.PortfolioAllocationAuthorized);
        Assert.False(r.TradingAuthorized);
        Assert.False(r.ExecutionAuthorized);
        Assert.False(r.PromotionAuthorized);
        Assert.False(r.IndependentEvidenceAuthenticated);
        Assert.Equal(64,r.EvidenceSha256.Length);
    }

    [Fact]
    public void Losses_and_zero_prior_dividends_are_not_imputed_or_ranked()
    {
        var r=Report(Filings);
        var b=Assert.Single(r.Rows,x=>x.Identity==B);
        Assert.Equal(0m,M(b,"REVENUE_GROWTH").Value);
        Assert.Equal(-.1m,M(b,"NET_MARGIN").Value);
        Assert.Equal(-.04m,M(b,"OPERATING_CASHFLOW_MARGIN").Value);
        foreach(var code in new[]{"RETURN_ON_AVERAGE_BOOK_EQUITY","CASH_CONVERSION","DIVIDEND_GROWTH","DIVIDEND_PAYOUT"})
        {
            Assert.Null(M(b,code).Value);
            Assert.Equal("DENOMINATOR_NONPOSITIVE",M(b,code).Status);
        }
        Assert.Equal(10,r.ComputedMetricCount);
    }

    [Fact]
    public void Zero_revenue_and_subcent_denominators_abstain_while_zero_dividend_with_positive_earnings_is_valid()
    {
        var x=Filings;
        x[0]=x[0] with {Revenue=0m,NetIncome=.0000000000000000000000000001m,BookEquity=.001m,
            OperatingCashFlow=1_000_000_000_000_000m,DividendsPaid=0m};
        x[1]=x[1] with {Revenue=.001m};
        var a=Assert.Single(Report(x).Rows,row=>row.Identity==A);
        Assert.Equal("DENOMINATOR_SUBCENT",M(a,"REVENUE_GROWTH").Status);
        Assert.Equal("DENOMINATOR_NONPOSITIVE",M(a,"NET_MARGIN").Status);
        Assert.Equal("DENOMINATOR_NONPOSITIVE",M(a,"OPERATING_CASHFLOW_MARGIN").Status);
        Assert.Equal("DENOMINATOR_SUBCENT",M(a,"CASH_CONVERSION").Status);
        Assert.Equal("DENOMINATOR_SUBCENT",M(a,"RETURN_ON_AVERAGE_BOOK_EQUITY").Status);
        Assert.Equal("DENOMINATOR_SUBCENT",M(a,"DIVIDEND_PAYOUT").Status);
        Assert.All(a.Metrics.Where(m=>m.Status!="DECLARED_RATIO"),m=>Assert.Null(m.Value));
        x[0]=x[0] with {NetIncome=1m};
        Assert.Equal(0m,M(Assert.Single(Report(x).Rows,row=>row.Identity==A),"DIVIDEND_PAYOUT").Value);
    }

    [Fact]
    public void Future_revision_even_invalid_cannot_change_values_or_evidence()
    {
        var before=Report(Filings);
        var later=Filings[0] with {Revision=99,PublishedUtc=Cutoff.AddDays(-1),AvailableUtc=Cutoff.AddSeconds(1),
            Currency="INVALID-FUTURE",Revenue=9_999m,NetIncome=9_999m};
        var after=Report([.. Filings,later]);
        Assert.Equal(before.PanelEvidenceSha256,after.PanelEvidenceSha256);
        Assert.Equal(before.EvidenceSha256,after.EvidenceSha256);
        Assert.Equal(before.Rows.SelectMany(r=>r.Metrics),after.Rows.SelectMany(r=>r.Metrics));
    }

    [Fact]
    public void Known_amendment_and_ordered_canonical_evidence()
    {
        var before=Report(Filings);
        var amendment=Filings[0] with {Revision=2,PublishedUtc=Cutoff.AddDays(-1),AvailableUtc=Cutoff,Revenue=200.00m};
        var one=Report([.. Filings,amendment]);
        var two=RacFundamentalFactorResearch.Build(Request with {ExpectedUniverse=[B,A],AsOfUtc=Cutoff.ToOffset(TimeSpan.FromHours(-4))},
            [Instrument(B),Instrument(A)],[amendment with {Revenue=200m,PublishedUtc=amendment.PublishedUtc.ToOffset(TimeSpan.FromHours(-4))},.. Filings.Reverse()]);
        Assert.NotEqual(before.EvidenceSha256,one.EvidenceSha256);
        Assert.Equal(one.EvidenceSha256,two.EvidenceSha256);
        Assert.Equal(1m,M(Assert.Single(one.Rows,row=>row.Identity==A),"REVENUE_GROWTH").Value);
        Assert.Equal(new[]{A,B},one.Rows.Select(r=>r.Identity));
    }

    [Fact]
    public void Incomplete_or_conflicting_universe_suppresses_all_metrics_without_dropping_member()
    {
        var missing=RacFundamentalFactorResearch.Build(Request,[Instrument(A)],Filings.Take(2).ToArray());
        var conflict=Report([.. Filings,Filings[0] with {Revenue=999m}]);
        foreach(var r in new[]{missing,conflict})
        {
            Assert.False(r.AllComparable);
            Assert.Equal("INCOMPLETE_PANEL_ABSTAIN",r.Status);
            Assert.Equal(2,r.ExpectedCount);
            Assert.Equal(0,r.ComputedMetricCount);
            Assert.All(r.Rows,row=>Assert.All(row.Metrics,m=>
            {
                Assert.Null(m.Value);
                Assert.Equal("PANEL_INCOMPLETE",m.Status);
            }));
            Assert.False(r.TradingAuthorized);
        }
        Assert.Contains("CATALOG_EVIDENCE_MISSING",Assert.Single(missing.Rows,row=>row.Identity==B).PanelFindings);
        Assert.Contains("CURRENT_CONFLICTING_REVISION",Assert.Single(conflict.Rows,row=>row.Identity==A).PanelFindings);
    }

    [Fact]
    public void Rejects_nonfictional_roster_and_malformed_known_data_without_price_or_portfolio_scope()
    {
        var nonSynthetic=A with {Symbol="ACTUAL3"};
        Assert.Throws<ArgumentException>(()=>RacFundamentalFactorResearch.Build(Request with {ExpectedUniverse=[nonSynthetic]},
            [Instrument(nonSynthetic)],[Filing(nonSynthetic,Current),Filing(nonSynthetic,Prior)]));
        Assert.Throws<ArgumentException>(()=>Report([.. Filings,Filings[0] with {Revenue=-1m}]));
        Assert.Throws<ArgumentException>(()=>RacFundamentalFactorResearch.Build(Request with {UniverseDeclaredUtc=Cutoff.AddSeconds(1)},
            [Instrument(A),Instrument(B)],Filings));
    }
}
