using RAC.Application;

namespace RAC.Tests;

public sealed class RacFinancialGoalPlanningTests
{
    private static readonly RacFinancialGoal Goal=new("goal-1","portfolio-a","BRL",1000,1200,new DateOnly(2027,1,1),2,100);
    private static readonly RacGoalScenario Stress=new("stress",-.1m,.02m,.01m);
    private static readonly RacGoalScenario Flat=new("flat",0,0,0);

    [Fact]
    public void ProjectsCalendarContributionsCostsAndRealValueWithoutAuthorization()
    {
        var report=RacFinancialGoalPlanning.Project(Goal,[Flat,Stress]);
        var flat=Assert.Single(report.Scenarios,x=>x.Id=="flat");
        Assert.Equal(1200m,flat.FinalNominal);
        Assert.Equal(1200m,flat.FinalReal);
        Assert.Equal(200m,flat.TotalPlannedContributions);
        Assert.Equal(0m,flat.RealShortfall);
        Assert.Equal(new DateOnly(2027,1,31),flat.Months[0].ContributionDate);
        Assert.Equal(new DateOnly(2027,2,28),flat.Months[1].ContributionDate);
        var stress=Assert.Single(report.Scenarios,x=>x.Id=="stress");
        Assert.Equal(991m,stress.Months[0].ClosingNominal);
        Assert.Equal(9m,stress.Months[0].Cost);
        Assert.Equal(982.981m,stress.FinalNominal);
        Assert.True(stress.FinalReal<stress.FinalNominal);
        Assert.True(stress.RealShortfall>0);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.ReturnGuaranteed);
    }

    [Fact]
    public void RequiresStressScenarioAndRejectsAmbiguousOrUnsafeInputs()
    {
        Assert.Throws<ArgumentException>(()=>RacFinancialGoalPlanning.Project(Goal,[Flat]));
        Assert.Throws<ArgumentException>(()=>RacFinancialGoalPlanning.Project(Goal,[Stress,Stress]));
        Assert.Throws<ArgumentException>(()=>RacFinancialGoalPlanning.Project(Goal with {Months=601},[Flat,Stress]));
        Assert.Throws<ArgumentException>(()=>RacFinancialGoalPlanning.Project(Goal with {StartMonth=new DateOnly(2027,1,2)},[Flat,Stress]));
        Assert.Throws<ArgumentException>(()=>RacFinancialGoalPlanning.Project(Goal,[Flat,Stress with {MonthlyGrossReturn=-1.01m}]));
    }
}
