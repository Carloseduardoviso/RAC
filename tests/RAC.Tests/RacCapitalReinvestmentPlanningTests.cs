using RAC.Application;
using RAC.Domain;

namespace RAC.Tests;

public sealed class RacCapitalReinvestmentPlanningTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,0,0,0,TimeSpan.Zero);
    private static PaperAccount Account(decimal cash=101.78m,decimal equity=101.78m,decimal contributions=100m)=>new()
    {
        Id=1,CashBrl=cash,LastEquityBrl=equity,TotalContributionsBrl=contributions,
        DailyStartEquityBrl=100,PeakEquityBrl=equity,UpdatedUtc=Now
    };
    private static PaperFill[] Fills()=>[
        new(){Id=1,Symbol="BTCUSDT",Side="BUY",Reason="synthetic",Quantity=1,PriceBrl=10,FeeBrl=.10m,ExecutedUtc=Now.AddMinutes(-10),SignalClosedUtc=Now.AddMinutes(-11)},
        new(){Id=2,Symbol="BTCUSDT",Side="SELL",Reason="synthetic",Quantity=1,PriceBrl=12,FeeBrl=.12m,RealizedPnlBrl=1.78m,ExecutedUtc=Now.AddMinutes(-5),SignalClosedUtc=Now.AddMinutes(-6)}
    ];
    private static RacTreasuryAccount Treasury(PaperAccount account)=>new("paper","account","BRL",account.CashBrl,account.CashBrl,Now);
    private static RacCapitalReinvestmentPlanning.Policy Policy(decimal reserve=0)=>new(true,100,reserve,true);
    private static RacCapitalReinvestmentPlanning.Result Evaluate(PaperAccount account,PaperFill[] fills,PaperPosition[] positions,
        RacCapitalReinvestmentPlanning.Policy policy,RacTreasuryAccount? treasury=null,RacTreasuryCommitment[]? commitments=null,
        RacCapitalReinvestmentPlanning.ProjectionRequest? request=null)=>
        RacCapitalReinvestmentPlanning.Evaluate(account,fills,positions,treasury??Treasury(account),commitments??[],policy,Now,TimeSpan.FromMinutes(5),request);

    [Fact]
    public void Realized_profit_cash_commitment_and_reserve_jointly_cap_reinvestment()
    {
        var account=Account();
        var commitments=new[]{
            new RacTreasuryCommitment("reserve","paper","account","BRL","portfolio",.5m,"RESERVE"),
            new RacTreasuryCommitment("obligation","paper","account","BRL","portfolio",1m,"COMMITMENT")};
        var result=Evaluate(account,Fills(),[],Policy(100),commitments:commitments);
        Assert.Equal("RESEARCH_PLANNING_ONLY",result.Status);
        Assert.Equal(1.78m,result.RealizedNetProfitBrl);
        Assert.Equal(1.78m,result.TotalNetProfitBrl);
        Assert.Equal(.78m,result.ResearchReinvestmentCeilingBrl);
        Assert.False(result.TradingAuthorized);Assert.False(result.TransferAuthorized);
        Assert.False(result.RiskIncreaseAuthorized);Assert.False(result.ReturnGuaranteed);
        Assert.False(result.IndependentEvidenceAuthenticated);
    }

    [Fact]
    public void Contributions_and_unrealized_gain_never_inflate_realized_profit_ceiling()
    {
        var baseResult=Evaluate(Account(),Fills(),[],Policy());
        var depositResult=Evaluate(Account(301.78m,301.78m,300m),Fills(),[],Policy());
        Assert.Equal(baseResult.ResearchReinvestmentCeilingBrl,depositResult.ResearchReinvestmentCeilingBrl);
        var openBuy=new PaperFill {Id=3,Symbol="ETHUSDT",Side="BUY",Reason="synthetic",Quantity=1,PriceBrl=10,FeeBrl=.10m,
            ExecutedUtc=Now.AddMinutes(-3),SignalClosedUtc=Now.AddMinutes(-4)};
        var position=new PaperPosition {Id=1,Symbol="ETHUSDT",Quantity=1,EntryPriceBrl=10,EntryFeeBrl=.10m,LastPriceBrl=30,
            OpenedUtc=openBuy.ExecutedUtc,SignalClosedUtc=openBuy.SignalClosedUtc};
        var openResult=Evaluate(Account(91.68m,121.68m),Fills().Append(openBuy).ToArray(),[position],Policy());
        Assert.Equal(1.78m,openResult.ResearchReinvestmentCeilingBrl);
        Assert.Equal(21.68m,openResult.TotalNetProfitBrl);
        Assert.Equal(19.9m,openResult.UnrealizedProfitBrl);
    }

    [Fact]
    public void Missing_or_inconsistent_ledger_and_settlement_block_reinvestment()
    {
        var account=Account();
        Assert.Equal("LEDGER_NOT_RECONCILED",Evaluate(Account(100,100),[],[],Policy()).Status);
        var invalid=Fills();invalid[1].RealizedPnlBrl=2m;
        Assert.Equal("LEDGER_NOT_RECONCILED",Evaluate(account,invalid,[],Policy()).Status);
        Assert.Equal("TREASURY_NOT_RECONCILED",Evaluate(account,Fills(),[],Policy(),Treasury(account) with {StatementSettledCash=100}).Status);
        Assert.Equal("TREASURY_NOT_RECONCILED",Evaluate(account,Fills(),[],Policy(),Treasury(account) with {ObservedUtc=Now.AddHours(-1)}).Status);
        var changed=Account(104,104);
        Assert.Equal("CAPITAL_NOT_RECONCILED",Evaluate(changed,Fills(),[],Policy()).Status);
    }

    [Fact]
    public void Opt_out_independent_risk_veto_and_account_lock_refuse_ceiling()
    {
        var account=Account();
        Assert.Equal("REINVESTMENT_OPT_OUT",Evaluate(account,Fills(),[],Policy() with {OptIn=false}).Status);
        Assert.Equal("RISK_REVIEW_REQUIRED",Evaluate(account,Fills(),[],Policy() with {IndependentRiskReviewApproved=false}).Status);
        account.RiskLocked=true;
        var locked=Evaluate(account,Fills(),[],Policy());
        Assert.Equal("RISK_BLOCKED",locked.Status);Assert.Equal(0m,locked.ResearchReinvestmentCeilingBrl);
        account=Account();account.DailyStartEquityBrl=200m;
        Assert.Equal("RISK_BLOCKED",Evaluate(account,Fills(),[],Policy()).Status);
        Assert.Equal(0m,Evaluate(Account(),Fills(),[],Policy(200)).ResearchReinvestmentCeilingBrl);
    }

    [Fact]
    public void Explicit_compound_scenarios_start_only_from_reconciled_ceiling_and_keep_adverse_result()
    {
        var account=Account();
        var request=new RacCapitalReinvestmentPlanning.ProjectionRequest("goal","portfolio",2m,new DateOnly(2027,1,1),2,0,
            [new("negative",-.2m,0,0),new("positive",.1m,0,0)]);
        var result=Evaluate(account,Fills(),[],Policy(101),request:request);
        Assert.Equal(.78m,result.ResearchReinvestmentCeilingBrl);
        var projection=Assert.IsType<RacFinancialGoalReport>(result.HypotheticalProjection);
        Assert.Equal(.4992m,projection.Scenarios.Single(x=>x.Id=="negative").FinalNominal);
        Assert.Equal(.9438m,projection.Scenarios.Single(x=>x.Id=="positive").FinalNominal);
        Assert.False(projection.ReturnGuaranteed);
        Assert.Null(Evaluate(account,Fills(),[],Policy() with {OptIn=false},request:request).HypotheticalProjection);
    }
}
