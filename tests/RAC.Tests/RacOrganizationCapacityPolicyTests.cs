using RAC.Application;
using Xunit;

public sealed class RacOrganizationCapacityPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026,12,19,12,0,0,TimeSpan.Zero);
    private static RacOrganizationCapacityPolicy.Limits Limits() => new(100,5,TimeSpan.FromHours(1),2);
    private static RacOrganizationCapacityPolicy.Snapshot Snapshot() => new(60,20,2,1,4,2,Now.AddHours(-2));

    [Fact]
    public void BoundsCandidatesByCapacityBudgetAndPending()
    {
        var decision = RacOrganizationCapacityPolicy.Evaluate(Limits(),Snapshot(),Now,100);
        Assert.Equal(2,decision.CandidateCount);
        Assert.False(decision.TradingAuthorized);
        Assert.Equal(1,RacOrganizationCapacityPolicy.Evaluate(Limits(),Snapshot(),Now,80).CandidateCount);
    }

    [Fact]
    public void BudgetIncreaseRequiresOwnerAndCannotProduceCandidates()
    {
        var decision = RacOrganizationCapacityPolicy.Evaluate(Limits(),Snapshot(),Now,101);
        Assert.Equal(0,decision.CandidateCount);
        Assert.True(decision.OwnerApprovalRequired);
        Assert.False(decision.TradingAuthorized);
    }

    [Fact]
    public void CooldownAndSustainedEvidencePreventOscillation()
    {
        Assert.Equal("COOLDOWN",RacOrganizationCapacityPolicy.Evaluate(Limits(),Snapshot() with { LastChange = Now.AddMinutes(-1) },Now,100).Reason);
        Assert.Equal("DEMAND_NOT_SUSTAINED",RacOrganizationCapacityPolicy.Evaluate(Limits(),Snapshot() with { ConsecutiveGaps = 1 },Now,100).Reason);
    }

    [Fact]
    public void RejectsInvalidAndExhaustedCapacity()
    {
        Assert.Throws<ArgumentException>(() => RacOrganizationCapacityPolicy.Evaluate(Limits(),Snapshot() with { UnitsPerAgent = 0 },Now,100));
        Assert.Throws<ArgumentException>(() => RacOrganizationCapacityPolicy.Evaluate(Limits(),Snapshot() with { LastChange = Now.AddMinutes(1) },Now,100));
        Assert.Equal(0,RacOrganizationCapacityPolicy.Evaluate(Limits(),Snapshot() with { UsedAndReservedUnits = long.MaxValue },Now,100).CandidateCount);
        Assert.Equal(0,RacOrganizationCapacityPolicy.Evaluate(Limits(),Snapshot() with { PendingAgents = 4 },Now,100).CandidateCount);
    }
}
