using Audit=RAC.Application.RacSyntheticModelObservationSummary;
namespace RAC.Tests;

public sealed class RacSyntheticModelObservationSummaryTests
{
    private static readonly Audit.Model A=new("demo-alpha",1),B=new("demo-beta",2);
    private static readonly string[] Cases=["demo-case-a","demo-case-b"];
    private static Audit.Observation Row(Audit.Model m,string id,decimal? v,long? ms,long? ram)=>
        new(m,id,v is null?"FAILURE_DECLARED":"COMPLETED_DECLARED",v,ms,ram);
    private static Audit.Observation[] Data()=>[Row(A,Cases[0],10,100,200),Row(A,Cases[1],20,200,300),
        Row(B,Cases[0],14,300,400),Row(B,Cases[1],22,400,500)];
    private static Audit.Report Run(params Audit.Observation[] rows)=>Audit.Summarize("SYNTHETIC_ONLY",[A,B],Cases,rows);

    [Fact]
    public void Declared_generic_measurements_and_resource_counts_are_descriptive_only()
    {
        var r=Run(Data());
        Assert.Equal(2,r.ModelRows.Count);
        Assert.Equal(2,r.ModelRows[0].Completed);
        Assert.Equal(150m,r.ModelRows[0].MeanDeclaredMilliseconds);
        Assert.Equal(300L,r.ModelRows[0].PeakDeclaredRamMiB);
        Assert.Equal(12m,r.CaseRows[0].Mean);
        Assert.Equal(4m,r.CaseRows[0].Spread);
        Assert.False(r.SelectionAuthorized);
        Assert.False(r.ModelExecuted);
        Assert.False(r.PredictionProvided);
        Assert.False(r.OptimizationPerformed);
    }

    [Fact]
    public void Missing_or_failed_measurement_does_not_invent_an_ensemble_mean()
    {
        var rows=Data();
        rows[2]=Row(B,Cases[0],null,null,null);
        var failed=Run(rows);
        Assert.Equal(1,failed.ModelRows[1].Failed);
        Assert.Null(failed.CaseRows[0].Mean);
        Assert.Equal(1,failed.CaseRows[0].KnownValues);
        var missing=Run(rows.Take(3).ToArray());
        Assert.Equal(1,missing.ModelRows[1].Missing);
        Assert.Null(missing.CaseRows[1].Mean);
    }

    [Fact]
    public void Missing_resource_values_are_not_reported_as_zero()
    {
        var rows=Data();rows[0]=rows[0] with{DeclaredMilliseconds=null,DeclaredRamMiB=null};
        var r=Run(rows);
        Assert.Null(r.ModelRows[0].MeanDeclaredMilliseconds);
        Assert.Null(r.ModelRows[0].PeakDeclaredRamMiB);
        Assert.Equal(12m,r.CaseRows[0].Mean);
    }

    [Fact]
    public void Rejects_out_of_roster_duplicate_and_nonfictional_inputs()
    {
        var rows=Data();
        Assert.Throws<ArgumentException>(()=>Run([..rows,rows[0]]));
        Assert.Throws<ArgumentException>(()=>Run(rows[0] with{Model=B with{Version=3}}));
        Assert.Throws<ArgumentException>(()=>Run(rows[0] with{CaseId="real-case"}));
        Assert.Throws<ArgumentException>(()=>Run(rows[0] with{DeclaredMilliseconds=-1}));
        Assert.Throws<ArgumentException>(()=>Audit.Summarize("LIVE",[A,B],Cases,rows));
    }

    [Fact]
    public void Digest_is_stable_and_changes_when_declarations_change()
    {
        var rows=Data();
        var a=Run(rows);
        var b=Audit.Summarize("SYNTHETIC_ONLY",[B,A],Cases.Reverse().ToArray(),rows.Reverse().ToArray());
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        rows[0]=rows[0] with{Value=11m};
        Assert.NotEqual(a.EvidenceSha256,Run(rows).EvidenceSha256);
    }
}
