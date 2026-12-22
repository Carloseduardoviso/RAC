namespace RAC.Application;

public sealed record RacFinancialGoal(string Id,string PortfolioId,string Currency,decimal InitialCapital,
    decimal TargetRealCapital,DateOnly StartMonth,int Months,decimal MonthlyPlannedContribution);
public sealed record RacGoalScenario(string Id,decimal MonthlyGrossReturn,decimal MonthlyInflation,decimal MonthlyCostRate);
public sealed record RacGoalMonth(DateOnly ContributionDate,decimal PlannedContribution,decimal Cost,
    decimal ClosingNominal,decimal ClosingReal);
public sealed record RacGoalProjection(string Id,decimal FinalNominal,decimal FinalReal,
    decimal TotalPlannedContributions,decimal TotalCosts,decimal RealShortfall,IReadOnlyList<RacGoalMonth> Months);
public sealed record RacFinancialGoalReport(string GoalId,string PortfolioId,string Currency,
    IReadOnlyList<RacGoalProjection> Scenarios)
{
    public bool TradingAuthorized=>false;
    public bool TransferAuthorized=>false;
    public bool ReturnGuaranteed=>false;
}

// Explicit hypothetical monthly scenarios. Growth and fees apply only to the
// opening balance; contribution is planned at month-end, never executed.
public static class RacFinancialGoalPlanning
{
    public static RacFinancialGoalReport Project(RacFinancialGoal goal,IReadOnlyList<RacGoalScenario> scenarios)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(scenarios);
        if(!RacTreasuryPlanning.ValidId(goal.Id)||!RacTreasuryPlanning.ValidId(goal.PortfolioId)||
           !RacTreasuryPlanning.ValidCurrency(goal.Currency)||!RacTreasuryPlanning.ValidAmount(goal.InitialCapital)||
           !RacTreasuryPlanning.ValidAmount(goal.TargetRealCapital)||goal.TargetRealCapital==0||
           !RacTreasuryPlanning.ValidAmount(goal.MonthlyPlannedContribution)||goal.Months is <1 or >600||
           goal.StartMonth.Day!=1||scenarios.Count is <2 or >12||
           scenarios.Any(x=>x is null||!RacTreasuryPlanning.ValidId(x.Id)||x.MonthlyGrossReturn is <-1m or >1m||
               x.MonthlyInflation is <-.02m or >.25m||x.MonthlyCostRate is <0 or >1m)||
           scenarios.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=scenarios.Count||
           !scenarios.Any(x=>x.MonthlyGrossReturn<0))
            throw new ArgumentException("Invalid goal or scenarios; explicitly include a negative return scenario.");

        var results=new List<RacGoalProjection>();
        try
        {
            // Validates that all scheduled dates fit within DateOnly's calendar.
            _=goal.StartMonth.AddMonths(goal.Months-1);
            foreach(var scenario in scenarios.OrderBy(x=>x.Id,StringComparer.Ordinal))
            {
                decimal balance=goal.InitialCapital,inflationIndex=1,costs=0,contributions=0;
                var months=new List<RacGoalMonth>(goal.Months);
                for(int i=0;i<goal.Months;i++)
                {
                    var current=goal.StartMonth.AddMonths(i);
                    var contributionDate=new DateOnly(current.Year,current.Month,DateTime.DaysInMonth(current.Year,current.Month));
                    var gross=balance*(1+scenario.MonthlyGrossReturn);
                    var fee=gross*scenario.MonthlyCostRate;
                    balance=gross-fee+goal.MonthlyPlannedContribution;
                    inflationIndex*=1+scenario.MonthlyInflation;
                    costs+=fee;
                    contributions+=goal.MonthlyPlannedContribution;
                    months.Add(new(contributionDate,goal.MonthlyPlannedContribution,fee,balance,balance/inflationIndex));
                }
                var final=months[^1];
                results.Add(new(scenario.Id,final.ClosingNominal,final.ClosingReal,contributions,costs,
                    Math.Max(0,goal.TargetRealCapital-final.ClosingReal),months.AsReadOnly()));
            }
        }
        catch(OverflowException ex)
        {
            throw new ArgumentException("Scenario exceeds representable numeric range; reduce the assumptions or horizon.",ex);
        }
        catch(ArgumentOutOfRangeException ex)
        {
            throw new ArgumentException("Goal calendar exceeds supported date range.",ex);
        }

        return new(goal.Id,goal.PortfolioId,goal.Currency,results.AsReadOnly());
    }
}
