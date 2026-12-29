using RAC.Application;
using static RAC.Application.RacCorporateCostAttribution;
namespace RAC.Tests;

public sealed class RacSyntheticEnergyCostTests
{
    private static readonly Period Day=new(new(2027,1,1),new(2027,1,1));
    private static readonly Recipient A=new("demo-a","demo-model"), B=new("demo-b","demo-model");
    private static RacSyntheticEnergyCost.Observation Sample()=>new("energy-1","fictional-meter-1",250m,4m,.805m,[new(A,1),new(B,1)]);
    private static RacSyntheticEnergyCost.Report Run(params RacSyntheticEnergyCost.Observation[] rows)=>
        RacSyntheticEnergyCost.Estimate("SYNTHETIC_ONLY",Day,Day.End,[A,B],rows);

    [Fact]
    public void Watt_hours_and_tariff_round_to_cents_then_allocate_without_losing_a_cent()
    {
        var r=Run(Sample());
        Assert.Equal(1m,r.TotalKwh);
        Assert.Equal(81,r.Attribution.TotalEstimatedCostCents);
        Assert.Equal(81,r.Attribution.EstimatedCostsByCategory[CostCategory.Energy]);
        Assert.Equal(41,r.Attribution.Rows.Single(x=>x.Recipient==A).EstimatedCostCents);
        Assert.Equal(40,r.Attribution.Rows.Single(x=>x.Recipient==B).EstimatedCostCents);
        Assert.False(r.MeasuredEnergyVerified);
        Assert.False(r.Attribution.EveryRecipientHasActualCostEvidence);
        Assert.False(r.Attribution.BudgetChangeAuthorized);
    }

    [Fact]
    public void Declared_zero_and_missing_measurement_are_distinct()
    {
        var r=Run(Sample() with{Wattage=0m});
        Assert.Equal(0m,r.TotalKwh);
        Assert.True(r.Attribution.Rows.Single(x=>x.Recipient==A).HasEstimatedCostEvidence);
        Assert.False(r.Attribution.Rows.Single(x=>x.Recipient==A).HasActualCostEvidence);
        Assert.Throws<ArgumentException>(()=>Run(Sample() with{Wattage=null}));
        Assert.Throws<ArgumentException>(()=>Run(Sample() with{TariffBrlPerKwh=null}));
    }

    [Fact]
    public void Multiple_declared_meter_lines_conserve_cost_including_shared_resources()
    {
        var a=Sample();
        var b=a with{Id="energy-2",SourceKey="fictional-meter-2",Wattage=500m,Hours=2m,TariffBrlPerKwh=1m,Shares=[new(B,1)]};
        var r=Run(a,b);
        Assert.Equal(2m,r.TotalKwh);
        Assert.Equal(181,r.Attribution.TotalEstimatedCostCents);
        Assert.Equal(181,r.Attribution.Rows.Sum(x=>x.EstimatedCostCents));
        Assert.Equal(140,r.Attribution.Rows.Single(x=>x.Recipient==B).EstimatedCostCents);
    }

    [Fact]
    public void Rejects_duplicate_source_or_foreign_recipient()
    {
        var a=Sample();
        Assert.Throws<ArgumentException>(()=>Run(a,a with{Id="energy-2"}));
        Assert.Throws<ArgumentException>(()=>Run(a with{Shares=[new(new("foreign","model"),1)]}));
    }

    [Fact]
    public void Negative_or_unavailable_inputs_and_invalid_scope_are_rejected()
    {
        Assert.Throws<ArgumentException>(()=>Run(Sample() with{Wattage=-1m}));
        Assert.Throws<ArgumentException>(()=>Run(Sample() with{Hours=25m}));
        Assert.Throws<ArgumentException>(()=>Run(Sample() with{TariffBrlPerKwh=-1m}));
        Assert.Throws<ArgumentException>(()=>Run());
        Assert.Throws<ArgumentException>(()=>RacSyntheticEnergyCost.Estimate("LIVE",Day,Day.End,[A,B],[Sample()]));
    }
}
