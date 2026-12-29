using RAC.Application;
using static RAC.Application.RacSyntheticDepartmentPlanReview;
namespace RAC.Tests;
public sealed class RacSyntheticDepartmentPlanReviewTests
{
    private static readonly DateOnly Start=new(2026,1,1),End=new(2026,1,31);
    private static readonly Declaration A=new("demo-a",10000,9000,5,4),B=new("demo-b",20000,25000,10,12);
    private static Report Run(params Declaration[] rows)=>Compare("SYNTHETIC_ONLY",Start,End,End,rows);
    [Fact]
    public void Compares_declared_costs_and_deliveries_by_department_and_total()
    {
        var r=Run(B,A);Assert.Equal("demo-a",r.Rows[0].DepartmentId);
        Assert.Equal(-1000,r.Rows[0].CostVarianceCents);Assert.Equal(-1,r.Rows[0].DeliveryVariance);
        Assert.Equal(5000,r.Rows[1].CostVarianceCents);Assert.Equal(2,r.Rows[1].DeliveryVariance);
        Assert.Equal(30000,r.Total.PlannedCostCents);Assert.Equal(34000,r.Total.DeclaredCostCents);
        Assert.Equal(4000,r.Total.CostVarianceCents);Assert.Equal(16,r.Total.DeclaredDeliveries);
        Assert.Equal(1,r.Total.DeliveryVariance);Assert.False(r.BudgetChangeAuthorized);
    }
    [Fact]
    public void Missing_observations_are_not_treated_as_zero()
    {
        var r=Run(A,B with{DeclaredCostCents=null,DeclaredDeliveries=null});
        Assert.Null(r.Rows[1].CostVarianceCents);Assert.Null(r.Total.DeclaredCostCents);
        Assert.Null(r.Total.DeliveryVariance);Assert.Equal(1,r.CostObservations);Assert.Equal(1,r.DeliveryObservations);
    }
    [Fact]
    public void Explicit_zero_is_a_known_observation()
    {
        var r=Run(A with{DeclaredCostCents=0,DeclaredDeliveries=0});
        Assert.Equal(-10000,r.Total.CostVarianceCents);Assert.Equal(-5,r.Total.DeliveryVariance);
        Assert.Equal(1,r.CostObservations);Assert.Equal(1,r.DeliveryObservations);
    }
    [Fact]
    public void Digest_is_order_independent_but_value_sensitive()
    {
        Assert.Equal(Run(A,B).EvidenceSha256,Run(B,A).EvidenceSha256);
        Assert.NotEqual(Run(A,B).EvidenceSha256,Run(A,B with{DeclaredCostCents=24000}).EvidenceSha256);
    }
    [Fact]
    public void Rejects_live_mode_future_period_invalid_values_and_duplicate_departments()
    {
        Assert.Throws<ArgumentException>(()=>Compare("LIVE",Start,End,End,[A]));
        Assert.Throws<ArgumentException>(()=>Compare("SYNTHETIC_ONLY",Start,End,Start,[A]));
        Assert.Throws<ArgumentException>(()=>Run(A,A));
        Assert.Throws<ArgumentException>(()=>Run(A with{DepartmentId="real-a"}));
        Assert.Throws<ArgumentException>(()=>Run(A with{DeclaredCostCents=-1}));
        Assert.Throws<ArgumentException>(()=>Run(A with{PlannedDeliveries=-1}));
    }
}
