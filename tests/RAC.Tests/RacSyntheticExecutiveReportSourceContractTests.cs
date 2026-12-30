using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacExecutiveReportPeriods;
using Adapter=RAC.Application.RacSyntheticExecutiveReportSourceContract;
using Reconciliation=RAC.Application.RacSyntheticExecutiveReportReconciliation;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportSourceContractTests
{
    private static readonly MetricKey Cost=new(Category.Costs,"demo-cost","BRL");
    private static readonly Window Jan=new(new(2028,1,1),new(2028,2,1));
    private static RacSyntheticExecutiveReportSeries.Request Plan()=>
        new("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",Cadence.Monthly,new(2028,2,20),1,[Cost]);
    private static Dictionary<string,object?> Record(char evidence,decimal? value=12.75m)=>new()
    {
        ["demo-environment"]="PAPER_DEMO",["demo-portfolio"]="demo-executive",
        ["demo-start"]="2028-01-01",["demo-end"]="2028-02-01",
        ["demo-category"]="Costs",["demo-metric"]="demo-cost",["demo-unit"]="BRL",
        ["demo-value"]=value,["demo-evidence"]=new string(evidence,64)
    };
    private static Reconciliation.Result Build(Dictionary<string,object?> primary,Dictionary<string,object?> review,int version=1)=>
        Adapter.Build(Plan(),version,JsonSerializer.SerializeToElement(new[]{primary}),JsonSerializer.SerializeToElement(new[]{review}));

    [Fact]
    public void Valid_versioned_sources_produce_same_package_as_typed_reconciliation()
    {
        var expected=Reconciliation.Build(Plan(),
            [new("PAPER_DEMO","demo-executive",Jan,Cost,12.75m,new('A',64))],
            [new("PAPER_DEMO","demo-executive",Jan,Cost,12.75m,new('B',64))]);
        var actual=Build(Record('A'),Record('B'));
        Assert.NotNull(actual.Package.Zip);
        Assert.Equal(expected.Package.Zip,actual.Package.Zip);
        Assert.Empty(actual.Findings);
    }

    [Fact]
    public void Missing_required_source_field_is_rejected_before_export()
    {
        var primary=Record('A');
        primary.Remove("demo-start");
        Assert.Throws<ArgumentException>(()=>Build(primary,Record('B')));
    }

    [Fact]
    public void Decimal_text_is_not_silently_converted()
    {
        var primary=Record('A');
        primary["demo-value"]="12.75";
        Assert.Throws<ArgumentException>(()=>Build(primary,Record('B')));
    }

    [Fact]
    public void Unknown_schema_version_requires_an_explicit_declaration()
    {
        Assert.Throws<ArgumentException>(()=>Build(Record('A'),Record('B'),2));
    }

    [Fact]
    public void Valid_but_different_values_are_not_reconciled()
    {
        var r=Build(Record('A'),Record('B',13m));
        Assert.Null(r.Package.Zip);
        Assert.Contains("VALUE_MISMATCH:demo-cost:2028-01-01",r.Findings);
    }

    [Fact]
    public void Null_value_remains_unknown_not_zero()
    {
        var r=Build(Record('A'),Record('B',null));
        Assert.Null(r.Package.Zip);
        Assert.Contains("UNKNOWN_VALUE:demo-cost:2028-01-01",r.Findings);
    }

    [Fact]
    public void Consumer_does_not_accept_unrecognized_category()
    {
        var primary=Record('A');
        primary["demo-category"]="Unknown";
        Assert.Throws<ArgumentException>(()=>Build(primary,Record('B')));
    }
}
