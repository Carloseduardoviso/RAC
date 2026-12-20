using RAC.Application;
using Xunit;
using static RAC.Application.RacOrganizationCapacityPolicy;

public sealed class RacOrganizationCapacityBudgetTests
{
    [Fact]
    public void MaximumBudgetCannotOverflowAndPendingReservationsRemainCounted()
    {
        var now = DateTimeOffset.UtcNow;
        var result = Evaluate(new(long.MaxValue,10,TimeSpan.FromMinutes(1),2),
            new(long.MaxValue-1,2,1,1,5,2,null),now,long.MaxValue);
        Assert.Equal(0,result.CandidateCount);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void BudgetIncreaseRequiresOwnerEvenDuringCooldown()
    {
        var now = DateTimeOffset.UtcNow;
        var result = Evaluate(new(100,10,TimeSpan.FromMinutes(1),2),
            new(10,2,1,0,5,2,now),now,101);
        Assert.True(result.OwnerApprovalRequired);
        Assert.Equal(0,result.CandidateCount);
        Assert.False(result.TradingAuthorized);
    }
}
