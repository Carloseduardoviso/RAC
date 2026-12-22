namespace RAC.Application;

public sealed record RacPatrimonialGoalRequest(string BrokerId,string AccountId,RacFinancialGoal Goal,
    IReadOnlyList<RacGoalScenario> Scenarios);

public sealed record RacPatrimonialSimulationRequest(string Mode,string ReportingCurrency,DateTimeOffset AsOfUtc,
    int MaxAgeMinutes,IReadOnlyList<RacTreasuryAccount> Accounts,IReadOnlyList<RacTreasuryCommitment> Commitments,
    IReadOnlyList<RacFxQuote> FxQuotes,IReadOnlyList<RacFxScenario> FxScenarios,IReadOnlyList<RacPatrimonialGoalRequest> Goals);

public sealed record RacPatrimonialGoalProjection(string BrokerId,string AccountId,RacFinancialGoalReport Projection);

public sealed record RacPatrimonialSimulationReport(string Mode,string Status,RacTreasuryPlan Treasury,
    RacFxCashExposureReport Fx,IReadOnlyList<RacPatrimonialGoalProjection> Goals,IReadOnlyList<string> Findings)
{
    public bool TradingAuthorized=>false;
    public bool TransferAuthorized=>false;
    public bool CurrencyExchangeAuthorized=>false;
    public bool ReturnGuaranteed=>false;
    public bool RealBalancesVerified=>false;
}

/// <summary>Compose existing calculators for bounded fictional scenarios, no persistence or external inputs.</summary>
public static class RacPatrimonialSimulation
{
    public const string SyntheticMode="SYNTHETIC_PAPER";

    public static RacPatrimonialSimulationReport Evaluate(RacPatrimonialSimulationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if(request.Mode!=SyntheticMode||request.AsOfUtc==default||request.MaxAgeMinutes is <1 or >1440||
            !RacTreasuryPlanning.ValidCurrency(request.ReportingCurrency))
            throw new ArgumentException("Invalid simulation boundary.");
        var accounts=Copy(request.Accounts,64);
        var commitments=Copy(request.Commitments,256);
        var quotes=Copy(request.FxQuotes,16);
        var fxScenarios=Copy(request.FxScenarios,4).Select(s=>
            s with{Shocks=Array.AsReadOnly(Copy(s.Shocks,16))}).ToArray();
        var goals=Copy(request.Goals,4).Select(g=>
            g with{Scenarios=Array.AsReadOnly(Copy(g.Scenarios,4))}).ToArray();
        if(goals.Length==0||goals.Any(g=>g.Goal is null||!RacTreasuryPlanning.ValidId(g.BrokerId)||
            !RacTreasuryPlanning.ValidId(g.AccountId)||!RacTreasuryPlanning.ValidId(g.Goal.Id)||
            !RacTreasuryPlanning.ValidId(g.Goal.PortfolioId)||!RacTreasuryPlanning.ValidCurrency(g.Goal.Currency)||
            !RacTreasuryPlanning.ValidAmount(g.Goal.InitialCapital)||g.Goal.Months is <1 or >120||
            g.Scenarios.Count<2)||goals.Select(g=>g.Goal.Id).Distinct(StringComparer.Ordinal).Count()!=goals.Length)
            throw new ArgumentException("Invalid or duplicate simulation goal.");

        var age=TimeSpan.FromMinutes(request.MaxAgeMinutes);
        var treasury=RacTreasuryPlanning.Evaluate(accounts,commitments,request.AsOfUtc,age);
        var fx=RacFxCashExposurePlanning.Evaluate(accounts,commitments,quotes,request.ReportingCurrency,
            request.AsOfUtc,age,fxScenarios);
        RacPatrimonialSimulationReport Blocked(string status,IEnumerable<string> findings)=>
            new(SyntheticMode,status,treasury,fx,Array.Empty<RacPatrimonialGoalProjection>(),
                Array.AsReadOnly(findings.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()));
        if(treasury.Status!="PLANNING_ONLY")return Blocked("RECONCILIATION_REQUIRED",treasury.Findings);
        if(fx.Status!="ESTIMATE_ONLY")return Blocked("INCOMPLETE_FX_EVIDENCE",fx.Findings);

        // Only uncommitted native cash in the exact account may support declared initial capital.
        // The FX estimate represents total cash, including reserved amounts, and is never a funding source.
        var funding=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var group in goals.GroupBy(g=>(g.BrokerId,g.AccountId,g.Goal.Currency)))
        {
            var account=treasury.Accounts.SingleOrDefault(a=>a.BrokerId==group.Key.BrokerId&&
                a.AccountId==group.Key.AccountId&&a.Currency==group.Key.Currency);
            if(account is null){funding.Add("GOAL_ACCOUNT_UNAVAILABLE");continue;}
            if(group.Sum(g=>g.Goal.InitialCapital)>account.PlanningHeadroom)funding.Add("GOAL_FUNDING_EXCEEDED");
        }
        if(funding.Count!=0)return Blocked("GOAL_FUNDING_UNAVAILABLE",funding);
        var projections=goals.OrderBy(g=>g.Goal.Id,StringComparer.Ordinal).Select(g=>
            new RacPatrimonialGoalProjection(g.BrokerId,g.AccountId,RacFinancialGoalPlanning.Project(g.Goal,g.Scenarios))).ToArray();
        return new(SyntheticMode,"SIMULATION_ONLY",treasury,fx,Array.AsReadOnly(projections),Array.Empty<string>());
    }

    private static T[] Copy<T>(IReadOnlyList<T> input,int max) where T:class
    {
        ArgumentNullException.ThrowIfNull(input);
        if(input.Count>max)throw new ArgumentException("Simulation input limit exceeded.");
        var rows=input.Take(max+1).ToArray();
        if(rows.Length>max||rows.Any(x=>x is null))throw new ArgumentException("Invalid simulation input.");
        return rows;
    }
}
