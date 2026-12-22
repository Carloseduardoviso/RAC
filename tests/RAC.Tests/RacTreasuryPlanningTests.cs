using RAC.Application;

namespace RAC.Tests;

public sealed class RacTreasuryPlanningTests
{
    private static readonly DateTimeOffset AsOf=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly RacTreasuryAccount Brl=new("broker-a","account-1","BRL",1000,1000,AsOf);
    private static readonly RacTreasuryAccount Usd=new("broker-a","account-1","USD",100,100,AsOf);
    private static readonly RacTreasuryCommitment Reserve=new("reserve-1","broker-a","account-1","BRL","portfolio-a",300,"RESERVE");
    private static readonly RacTreasuryCommitment Pending=new("commitment-2","broker-a","account-1","BRL","portfolio-b",200,"COMMITMENT");

    [Fact]
    public void DeduplicatesExactEvidenceAndSegregatesCurrencyAndPortfolioCommitments()
    {
        var result=RacTreasuryPlanning.Evaluate([Brl,Usd,Brl],[Reserve,Reserve,Pending],AsOf,TimeSpan.FromHours(1));
        Assert.Equal("PLANNING_ONLY",result.Status);
        var brl=Assert.Single(result.Accounts,x=>x.Currency=="BRL");
        Assert.Equal(300,brl.Reserved);
        Assert.Equal(200,brl.Committed);
        Assert.Equal(500,brl.PlanningHeadroom);
        Assert.Equal(100,Assert.Single(result.Accounts,x=>x.Currency=="USD").PlanningHeadroom);
        Assert.Empty(result.Findings);
        Assert.False(result.TradingAuthorized);
        Assert.False(result.TransferAuthorized);
    }

    [Fact]
    public void BlocksAllHeadroomOnConflictingEvidenceOrWrongCurrencyCommitments()
    {
        var result=RacTreasuryPlanning.Evaluate([Brl,Usd,Brl with {StatementSettledCash=999}],
            [Reserve,Reserve with {Amount=301},Pending with {Currency="EUR"}],AsOf,TimeSpan.FromHours(1));
        Assert.Equal("RECONCILIATION_REQUIRED",result.Status);
        Assert.All(result.Accounts,x=>Assert.Equal(0,x.PlanningHeadroom));
        Assert.Contains("CONFLICTING_ACCOUNT",result.Findings);
        Assert.Contains("CONFLICTING_COMMITMENT",result.Findings);
        Assert.Contains("UNKNOWN_ACCOUNT",result.Findings);
    }

    [Fact]
    public void BlocksHeadroomOnMismatchStalenessAndOversubscription()
    {
        var result=RacTreasuryPlanning.Evaluate([Brl with {StatementSettledCash=999},
            Usd with {ObservedUtc=AsOf.AddHours(-2)}],
            [Reserve with {Amount=900},Pending],AsOf,TimeSpan.FromHours(1));
        Assert.Equal("RECONCILIATION_REQUIRED",result.Status);
        Assert.Contains("CASH_MISMATCH",result.Findings);
        Assert.Contains("STALE_OR_FUTURE_EVIDENCE",result.Findings);
        Assert.Contains("OVERCOMMITTED_ACCOUNT",result.Findings);
        Assert.All(result.Accounts,x=>Assert.Equal(0,x.PlanningHeadroom));
    }

    [Fact]
    public void ProducesOrderIndependentSnapshotAndRejectsAmbiguousAccountIdentity()
    {
        var a=RacTreasuryPlanning.Evaluate([Brl,Usd],[Reserve,Pending],AsOf,TimeSpan.FromHours(1));
        var b=RacTreasuryPlanning.Evaluate([Usd,Brl,Brl],[Pending,Reserve,Reserve],AsOf,TimeSpan.FromHours(1));
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.NotEqual(a.EvidenceSha256,RacTreasuryPlanning.Evaluate([Brl,Usd],[Reserve with {Amount=301},Pending],AsOf,TimeSpan.FromHours(1)).EvidenceSha256);
        Assert.Throws<ArgumentException>(()=>RacTreasuryPlanning.Evaluate([Brl with {BrokerId="broker-A"}],[],AsOf,TimeSpan.FromHours(1)));
        Assert.Throws<ArgumentException>(()=>RacTreasuryPlanning.Evaluate([Brl],[],AsOf,TimeSpan.Zero));
        Assert.Throws<ArgumentException>(()=>RacTreasuryPlanning.Evaluate([Brl],[Reserve with {Amount=-1}],AsOf,TimeSpan.FromHours(1)));
    }
}
