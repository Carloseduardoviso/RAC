using System.Security.Cryptography;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

/// <summary>
/// Conservative single BRL PAPER-account reinvestment assessment. Combines
/// existing ledger, capital-growth, treasury and hypothetical-goal policies.
/// No execution, allocation, transfer, risk-limit modification or forecast assurance.
/// Caller-declared evidence is not authenticated independent review.
/// </summary>
public static class RacCapitalReinvestmentPlanning
{
    public sealed record Policy(bool OptIn,decimal ReinvestmentPercent,decimal TotalReserveFloorBrl,
        bool IndependentRiskReviewApproved);
    public sealed record ProjectionRequest(string GoalId,string PortfolioId,decimal TargetRealBrl,DateOnly StartMonth,
        int Months,decimal MonthlyPlannedContributionBrl,IReadOnlyList<RacGoalScenario> Scenarios);
    public sealed record Result(string Status,decimal? RealizedNetProfitBrl,decimal? UnrealizedProfitBrl,
        decimal? TotalNetProfitBrl,decimal ResearchReinvestmentCeilingBrl,string? TreasuryEvidenceSha256,
        string? EvidenceSha256,RacFinancialGoalReport? HypotheticalProjection)
    {
        public bool TradingAuthorized=>false;
        public bool TransferAuthorized=>false;
        public bool RiskIncreaseAuthorized=>false;
        public bool ReturnGuaranteed=>false;
        public bool IndependentEvidenceAuthenticated=>false;
    }

    public static Result Evaluate(PaperAccount account,IReadOnlyList<PaperFill> fills,
        IReadOnlyList<PaperPosition> positions,RacTreasuryAccount treasury,
        IReadOnlyList<RacTreasuryCommitment> commitments,Policy policy,
        DateTimeOffset asOf,TimeSpan maxAge,ProjectionRequest? projection=null)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(fills);
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(treasury);
        ArgumentNullException.ThrowIfNull(commitments);
        ArgumentNullException.ThrowIfNull(policy);
        if(account.Id!=1 || !RacTreasuryPlanning.ValidAmount(account.CashBrl) ||
            !RacTreasuryPlanning.ValidAmount(account.TotalContributionsBrl) ||
            !RacTreasuryPlanning.ValidAmount(account.LastEquityBrl) ||
            !RacTreasuryPlanning.ValidAmount(account.DailyStartEquityBrl) ||
            !RacTreasuryPlanning.ValidAmount(account.PeakEquityBrl) ||
            policy.ReinvestmentPercent is <0m or >100m ||
            !RacTreasuryPlanning.ValidAmount(policy.TotalReserveFloorBrl) ||
            maxAge<=TimeSpan.Zero || maxAge>TimeSpan.FromDays(30))
            throw new ArgumentException("Invalid capital planning inputs.");

        static Result Block(string status)=>new(status,null,null,null,0m,null,null,null);
        if(account.UpdatedUtc>asOf || asOf-account.UpdatedUtc>maxAge)
            return Block("CAPITAL_EVIDENCE_STALE");
        if(fills.Count>PaperLedgerAssessment.MaxFills || positions.Count>RacMarketSymbols.Supported.Length ||
            fills.Any(x=>x is null || x.ExecutedUtc>asOf || x.SignalClosedUtc>x.ExecutedUtc || x.ExecutedUtc>account.UpdatedUtc) ||
            positions.Any(x=>x is null || x.OpenedUtc>account.UpdatedUtc || x.LastPriceBrl<=0m || x.SignalClosedUtc>x.OpenedUtc))
            return Block("LEDGER_NOT_RECONCILED");
        var ledger=PaperLedgerAssessment.Evaluate(fills,positions);
        if(ledger.Status!="RECONCILED_CLOSED_TRADES" || ledger.RealizedNetPnlBrl is null)
            return Block("LEDGER_NOT_RECONCILED");

        // Treasury reconciles declared settled BRL cash and commitments; a mark
        // on an open position is not settled cash. No second allocation engine.
        if(treasury.Currency!="BRL" || treasury.LedgerSettledCash!=account.CashBrl)
            return Block("TREASURY_NOT_RECONCILED");
        var cashPlan=RacTreasuryPlanning.Evaluate([treasury],commitments,asOf,maxAge);
        if(cashPlan.Status!="PLANNING_ONLY" || cashPlan.Accounts.Count!=1)
            return Block("TREASURY_NOT_RECONCILED");
        var cash=cashPlan.Accounts.Single();

        try
        {
            var marked=positions.Sum(x=>x.Quantity*x.LastPriceBrl);
            var openBasis=positions.Sum(x=>x.Quantity*x.EntryPriceBrl+x.EntryFeeBrl);
            var growth=RafaelCapitalGrowth.Evaluate(new(account.CashBrl,marked,openBasis,
                account.TotalContributionsBrl,ledger.RealizedNetPnlBrl.Value,account.RiskLocked),policy.ReinvestmentPercent);
            if(growth.Status=="RECONCILIATION_REQUIRED" || growth.Equity!=account.LastEquityBrl)
                return Block("CAPITAL_NOT_RECONCILED");

            var evidence=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
                Schema="RAC_PAPER_CAPITAL_REINVESTMENT_DECLARATION_V1",AsOfUtc=asOf.ToUniversalTime(),MaxAgeTicks=maxAge.Ticks,
                Account=account,Fills=fills.OrderBy(x=>x.Id).ToArray(),Positions=positions.OrderBy(x=>x.Id).ToArray(),
                Treasury=cashPlan.EvidenceSha256,Policy=policy,Projection=projection})));
            Result Plan(string status,decimal ceiling=0m,RacFinancialGoalReport? report=null)=>
                new(status,ledger.RealizedNetPnlBrl,growth.UnrealizedProfit,growth.TotalNetProfit,
                    ceiling,cashPlan.EvidenceSha256,evidence,report);
            // Reapply the existing risk policy without modifying, clearing or
            // overriding it. No caller flags can cure a persisted risk lock.
            if(account.RiskLocked || PaperRisk.LockReason(growth.Equity,account.DailyStartEquityBrl,account.PeakEquityBrl)!=null)
                return Plan("RISK_BLOCKED");
            if(!policy.OptIn)return Plan("REINVESTMENT_OPT_OUT");
            if(!policy.IndependentRiskReviewApproved)return Plan("RISK_REVIEW_REQUIRED");

            // The configured reserve floor is TOTAL reserve, not a second
            // deduction for the same reserve already counted by Treasury.
            var additionalReserve=Math.Max(0m,policy.TotalReserveFloorBrl-cash.Reserved);
            var uncommittedCash=Math.Max(0m,cash.PlanningHeadroom-additionalReserve);
            var ceiling=decimal.Round(Math.Min(growth.ResearchReinvestmentCeiling,uncommittedCash),2,MidpointRounding.ToZero);
            if(ceiling<=0m)return Plan("NO_REINVESTABLE_PROFIT");
            // Reuse the existing hypothetical compound-return scenario model.
            // Initial capital here is only the assessed ceiling, not account
            // equity, with planned contributions kept separate from profit.
            RacFinancialGoalReport? report=null;
            if(projection is not null)
            {
                var currentMonth=new DateOnly(asOf.UtcDateTime.Year,asOf.UtcDateTime.Month,1);
                if(projection.StartMonth<currentMonth)
                    throw new ArgumentException("Projection must not begin before the assessment month.");
                report=RacFinancialGoalPlanning.Project(new RacFinancialGoal(projection.GoalId,projection.PortfolioId,"BRL",
                    ceiling,projection.TargetRealBrl,projection.StartMonth,projection.Months,
                    projection.MonthlyPlannedContributionBrl),projection.Scenarios);
            }
            return Plan("RESEARCH_PLANNING_ONLY",ceiling,report);
        }
        catch(OverflowException)
        {
            return Block("CAPITAL_NOT_RECONCILED");
        }
    }
}
