using RAC.Application;
namespace RAC.Tests;

public sealed class RacPatrimonialSimulationTests
{
    internal static DateTimeOffset AsOf => new(2026,12,20,12,0,0,TimeSpan.Zero);
    internal static RacPatrimonialSimulationRequest Fixture()
    {
        var observed=AsOf.AddMinutes(-2);
        return new("SYNTHETIC_PAPER","BRL",AsOf,10,
            [new("synthetic-broker","synthetic-brl","BRL",1000m,1000m,observed),
             new("synthetic-broker","synthetic-usd","USD",100m,100m,observed)],
            [new("reserve-1","synthetic-broker","synthetic-brl","BRL","goal-a",300m,"RESERVE"),
             new("commit-1","synthetic-broker","synthetic-brl","BRL","goal-a",200m,"COMMITMENT")],
            [new("fx-1","synthetic-source","USD","BRL",5m,.01m,observed,AsOf.AddMinutes(-1),new string('A',64))],
            [new("fx-stress",[new("USD",-.1m)])],
            [Goal("goal-a",400m),Goal("goal-b",100m)]);
    }
    private static RacPatrimonialGoalRequest Goal(string id,decimal initial,string currency="BRL",string account="synthetic-brl") =>
        new("synthetic-broker",account,new(id,id,currency,initial,1000m,new DateOnly(2027,1,1),2,100m),
            [new("neutral",0m,0m,0m),new("stress",-.1m,.02m,.01m)]);

    [Fact]
    public void NativeHeadroomFundsExplicitGoalsAndFxIsOnlyAnEstimate()
    {
        var report=RacPatrimonialSimulation.Evaluate(Fixture());
        Assert.Equal("SIMULATION_ONLY",report.Status);
        Assert.Equal("SYNTHETIC_PAPER",report.Mode);
        Assert.Equal(500m,report.Treasury.Accounts.Single(a=>a.Currency=="BRL").PlanningHeadroom);
        Assert.Equal(1495m,report.Fx.TotalNetReportingValue);
        Assert.Equal(2,report.Goals.Count);
        var projection=report.Goals.Single(g=>g.Projection.GoalId=="goal-a");
        Assert.Equal("synthetic-brl",projection.AccountId);
        Assert.Equal(600m,projection.Projection.Scenarios.Single(x=>x.Id=="neutral").FinalNominal);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.CurrencyExchangeAuthorized);
        Assert.False(report.ReturnGuaranteed);
        Assert.False(report.RealBalancesVerified);
    }

    [Fact]
    public void CombinedGoalsCannotReuseHeadroomEvenIfFxValueWouldCover()
    {
        var request=Fixture() with{Goals=[Goal("goal-a",400m),Goal("goal-b",101m)]};
        var report=RacPatrimonialSimulation.Evaluate(request);
        Assert.Equal("GOAL_FUNDING_UNAVAILABLE",report.Status);
        Assert.Contains("GOAL_FUNDING_EXCEEDED",report.Findings);
        Assert.Empty(report.Goals);
        report=RacPatrimonialSimulation.Evaluate(Fixture() with{Goals=[Goal("goal-a",100m,"BRL","synthetic-usd")]});
        Assert.Contains("GOAL_ACCOUNT_UNAVAILABLE",report.Findings);
        Assert.Empty(report.Goals);
    }

    [Fact]
    public void IncompleteTreasuryOrFxSuppressesAllGoalProjections()
    {
        var original=Fixture();
        var accounts=original.Accounts.ToArray();
        accounts[0]=accounts[0] with{StatementSettledCash=999m};
        var report=RacPatrimonialSimulation.Evaluate(original with{Accounts=accounts});
        Assert.Equal("RECONCILIATION_REQUIRED",report.Status);
        Assert.Empty(report.Goals);
        report=RacPatrimonialSimulation.Evaluate(original with{FxQuotes=[]});
        Assert.Equal("INCOMPLETE_FX_EVIDENCE",report.Status);
        Assert.Empty(report.Goals);
        Assert.Null(report.Fx.TotalNetReportingValue);
    }

    [Fact]
    public void ExplicitSyntheticModeAndBoundedUniqueGoalsRequired()
    {
        var request=Fixture();
        Assert.Throws<ArgumentException>(()=>RacPatrimonialSimulation.Evaluate(request with{Mode="REAL"}));
        Assert.Throws<ArgumentException>(()=>RacPatrimonialSimulation.Evaluate(request with{Goals=[Goal("goal-a",1m),Goal("goal-a",1m)]}));
        Assert.Throws<ArgumentException>(()=>RacPatrimonialSimulation.Evaluate(request with{Goals=[]}));
        Assert.Throws<ArgumentException>(()=>RacPatrimonialSimulation.Evaluate(request with{MaxAgeMinutes=0}));
        Assert.Throws<ArgumentException>(()=>RacPatrimonialSimulation.Evaluate(request with{Goals=Enumerable.Range(1,5).Select(i=>Goal("goal-"+i,1m)).ToArray()}));
    }
}
