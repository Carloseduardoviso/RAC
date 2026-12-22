using RAC.Application;

namespace RAC.Tests;

public sealed class RacFxCashExposurePlanningTests
{
    private static readonly DateTimeOffset AsOf = new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly string Proof = new('A',64);
    private static readonly RacTreasuryAccount Brl = new("broker-a","account-1","BRL",1000,1000,AsOf);
    private static readonly RacTreasuryAccount Usd = new("broker-a","account-1","USD",100,100,AsOf);
    private static readonly RacTreasuryCommitment Reserve = new("reserve-a","broker-a","account-1","BRL","portfolio-a",300,"RESERVE");
    private static readonly RacFxQuote Quote = new("quote-usd","source-a","USD","BRL",5m,.02m,
        AsOf.AddMinutes(-10),AsOf.AddMinutes(-5),Proof);
    private static readonly RacFxScenario Stress = new("stress",new[]{new RacFxShock("USD",-.2m)});

    private static RacFxCashExposureReport Evaluate(IReadOnlyList<RacFxQuote> quotes,
        IReadOnlyList<RacTreasuryAccount>? accounts = null, IReadOnlyList<RacFxScenario>? scenarios = null) =>
        RacFxCashExposurePlanning.Evaluate(accounts ?? new[]{Brl,Usd},new[]{Reserve},quotes,
            "BRL",AsOf,TimeSpan.FromHours(1),scenarios);

    [Fact]
    public void ReportsSettledCashExposureSeparatelyFromNativeHeadroomAndEstimatedConversionCost()
    {
        var report = Evaluate([Quote],scenarios:[Stress]);
        Assert.Equal("ESTIMATE_ONLY",report.Status);
        Assert.Equal("SETTLED_CASH_ONLY",report.Scope);
        var brl=Assert.Single(report.Currencies,x=>x.Currency=="BRL");
        var usd=Assert.Single(report.Currencies,x=>x.Currency=="USD");
        Assert.Equal(1000m,brl.SettledCash);
        Assert.Equal(700m,brl.PlanningHeadroom);
        Assert.Equal(100m,usd.SettledCash);
        Assert.Equal(100m,usd.PlanningHeadroom);
        Assert.Equal(5m,usd.Rate);
        Assert.Equal(500m,usd.GrossReportingValue);
        Assert.Equal(10m,usd.EstimatedConversionCost);
        Assert.Equal(490m,usd.NetReportingValue);
        Assert.Equal("source-a",usd.Quote!.SourceId);
        Assert.Equal(Proof,usd.Quote.SourceEvidenceSha256);
        Assert.Equal(AsOf.AddMinutes(-5),usd.Quote.AvailableUtc);
        Assert.Equal(1500m,report.TotalGrossReportingValue);
        Assert.Equal(10m,report.TotalEstimatedConversionCost);
        Assert.Equal(1490m,report.TotalNetReportingValue);
        var stress=Assert.Single(report.Scenarios);
        Assert.Equal(1400m,stress.TotalGrossReportingValue);
        Assert.Equal(8m,stress.TotalEstimatedConversionCost);
        Assert.Equal(1392m,stress.TotalNetReportingValue);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.CurrencyExchangeAuthorized);
    }

    [Fact]
    public void IdenticalDuplicatesAndInputOrderingAreIdempotentButCostsAndScenariosChangeDigest()
    {
        var one=Evaluate([Quote],scenarios:[Stress]);
        var duplicate=Evaluate([Quote with { ObservedUtc=Quote.ObservedUtc.ToOffset(TimeSpan.FromHours(-4)) },Quote],
            [Usd,Brl,Brl],scenarios:[Stress]);
        Assert.Equal(one.EvidenceSha256,duplicate.EvidenceSha256);
        Assert.Equal(1490m,duplicate.TotalNetReportingValue);
        Assert.NotEqual(one.EvidenceSha256,Evaluate([Quote with { CostRate=.03m }],scenarios:[Stress]).EvidenceSha256);
        Assert.NotEqual(one.EvidenceSha256,Evaluate([Quote],scenarios:[Stress with {Shocks=[new("USD",-.1m)]}]).EvidenceSha256);
    }

    [Fact]
    public void MissingQuoteWithholdsAggregateRatherThanTreatingForeignCashAsZero()
    {
        var report=Evaluate([],scenarios:[Stress]);
        Assert.Equal("INCOMPLETE_EVIDENCE",report.Status);
        Assert.Contains("MISSING_QUOTE:USD",report.Findings);
        Assert.Equal(100m,Assert.Single(report.Currencies,x=>x.Currency=="USD").SettledCash);
        Assert.Null(report.TotalGrossReportingValue);
        Assert.Null(report.TotalNetReportingValue);
        Assert.Null(Assert.Single(report.Scenarios).TotalGrossReportingValue);
    }

    [Fact]
    public void UnknownCostPreservesGrossEstimateButNeverInventsNet()
    {
        var result=Evaluate([Quote with { CostRate=null }],scenarios:[Stress]);
        Assert.Equal("INCOMPLETE_EVIDENCE",result.Status);
        Assert.Contains("MISSING_COST:USD",result.Findings);
        Assert.Equal(1500m,result.TotalGrossReportingValue);
        Assert.Null(result.TotalEstimatedConversionCost);
        Assert.Null(result.TotalNetReportingValue);
        Assert.Equal(1400m,Assert.Single(result.Scenarios).TotalGrossReportingValue);
        Assert.Null(result.Scenarios[0].TotalNetReportingValue);
    }

    [Theory]
    [InlineData("future-publication")]
    [InlineData("stale-observation")]
    [InlineData("before-observation")]
    public void PointInTimeEvidenceCannotBeReplacedByLaterAvailabilityOrStaleRate(string kind)
    {
        var quote=kind switch
        {
            "future-publication"=>Quote with { AvailableUtc=AsOf.AddSeconds(1) },
            "stale-observation"=>Quote with {ObservedUtc=AsOf.AddHours(-2)},
            "before-observation"=>Quote with {AvailableUtc=Quote.ObservedUtc.AddSeconds(-1)},
            _=>throw new ArgumentException()
        };
        var report=Evaluate([quote]);
        Assert.Equal("INCOMPLETE_EVIDENCE",report.Status);
        Assert.Contains("QUOTE_UNUSABLE_AT_ASOF:USD",report.Findings);
        Assert.Null(report.TotalGrossReportingValue);
    }

    [Fact]
    public void ConflictingQuoteIdAndDistinctCandidateQuotesCannotBeSilentlyChosen()
    {
        var collision=Evaluate([Quote,Quote with { Rate=6 }]);
        Assert.Contains("CONFLICTING_QUOTE_ID",collision.Findings);
        Assert.Null(collision.TotalGrossReportingValue);
        var ambiguous=Evaluate([Quote,Quote with {Id="quote-another",SourceId="source-b"}]);
        Assert.Contains("AMBIGUOUS_QUOTE:USD",ambiguous.Findings);
        Assert.Null(ambiguous.TotalGrossReportingValue);
    }

    [Fact]
    public void TreasuryReconciliationDenialAndDirectQuoteDirectionArePreserved()
    {
        var denied=Evaluate([Quote],[Brl,Usd with {StatementSettledCash=99}]);
        Assert.Equal("RECONCILIATION_REQUIRED",denied.Status);
        Assert.Contains("CASH_MISMATCH",denied.Findings);
        Assert.Empty(denied.Currencies);
        Assert.Null(denied.TotalGrossReportingValue);
        Assert.Throws<ArgumentException>(()=>Evaluate([Quote with {FromCurrency="BRL",ReportingCurrency="USD"}]));
        Assert.Throws<ArgumentException>(()=>Evaluate([Quote with {Rate=0}]));
        Assert.Throws<ArgumentException>(()=>Evaluate([Quote with {CostRate=-.01m}]));
        Assert.Throws<ArgumentException>(()=>Evaluate([Quote with {SourceEvidenceSha256="unknown"}]));
    }

    [Fact]
    public void ScenarioCannotSilentlyAssumeUnspecifiedCurrencyShockOrShockReportingCurrency()
    {
        Assert.Throws<ArgumentException>(()=>Evaluate([Quote],scenarios:[new("stress",[])]));
        Assert.Throws<ArgumentException>(()=>Evaluate([Quote],scenarios:[new("stress",[new("BRL",-.1m),new("USD",-.2m)])]));
        Assert.Throws<ArgumentException>(()=>Evaluate([Quote],scenarios:[new("stress",[new("USD",-.1m),new("USD",-.2m)])]));
        Assert.Throws<ArgumentException>(()=>Evaluate([Quote],scenarios:[new("stress",[new("USD",-1.01m)])]));
    }

    [Fact]
    public void FutureAndStaleQuotesCannotLeakRatesIntoPointInTimeReport()
    {
        foreach(var unusable in new[]{
            Quote with {AvailableUtc=AsOf.AddSeconds(1)},
            Quote with {ObservedUtc=AsOf.AddHours(-2)}
        })
        {
            var report=Evaluate([unusable]);
            var usd=Assert.Single(report.Currencies,x=>x.Currency=="USD");
            Assert.Null(usd.Rate);
            Assert.Null(usd.Quote);
            Assert.Null(usd.GrossReportingValue);
        }
    }

    [Fact]
    public void AuditRetainsNativeAccountSegregationAsOfAndExplicitScenarioAssumptions()
    {
        var second=Usd with {AccountId="account-2",LedgerSettledCash=20,StatementSettledCash=20};
        var report=Evaluate([Quote],[Brl,Usd,second],scenarios:[Stress]);
        Assert.Equal(AsOf,report.AsOfUtc);
        Assert.Equal(TimeSpan.FromHours(1),report.MaxEvidenceAge);
        Assert.Equal(120m,Assert.Single(report.Currencies,x=>x.Currency=="USD").SettledCash);
        Assert.Equal(100m,Assert.Single(report.NativeAccounts,x=>x.Currency=="USD"&&x.AccountId=="account-1").SettledCash);
        Assert.Equal(20m,Assert.Single(report.NativeAccounts,x=>x.Currency=="USD"&&x.AccountId=="account-2").SettledCash);
        var shock=Assert.Single(Assert.Single(report.Scenarios).Shocks);
        Assert.Equal("USD",shock.Currency);
        Assert.Equal(-.2m,shock.RateChange);
        Assert.Empty(Evaluate([Quote],[Brl,Usd with {StatementSettledCash=99}]).NativeAccounts);
    }
}
