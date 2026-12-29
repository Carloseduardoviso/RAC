using RAC.Application;
using static RAC.Application.RacSyntheticMultimodalInventory;
namespace RAC.Tests;
public sealed class RacSyntheticMultimodalInventoryTests
{
    private static readonly Artifact Doc=new("demo-doc",Kind.Document,"demo-source-a",3,null,null,null);
    private static readonly Artifact Image=new("demo-image",Kind.Image,"demo-source-b",null,640,480,null);
    private static readonly Artifact Chart=new("demo-chart",Kind.Chart,"demo-source-c",null,null,null,12);
    private static Report Run(params Artifact[] rows)=>Inspect("SYNTHETIC_ONLY",rows);
    [Fact]
    public void Reports_all_three_declared_modalities()
    {
        var r=Run(Chart,Image,Doc);
        Assert.True(r.CoverageComplete);
        Assert.Equal(1,r.DocumentCount);Assert.Equal(1,r.ImageCount);Assert.Equal(1,r.ChartCount);
        Assert.Equal(3,r.TotalPages);Assert.Equal(307200L,r.TotalPixels);Assert.Equal(12,r.TotalChartPoints);
        Assert.False(r.ContentInspected);Assert.False(r.InferenceExecuted);
    }
    [Fact]
    public void Missing_modalities_report_incomplete_coverage()
    {
        var r=Run(Doc);Assert.False(r.CoverageComplete);
        Assert.Equal(0,r.ImageCount);Assert.Equal(0,r.ChartCount);
    }
    [Fact]
    public void Reordered_inputs_have_same_digest_and_source_change_is_observable()
    {
        Assert.Equal(Run(Doc,Chart,Image).EvidenceSha256,Run(Image,Chart,Doc).EvidenceSha256);
        Assert.NotEqual(Run(Doc).EvidenceSha256,Run(Doc with{SourceId="demo-other"}).EvidenceSha256);
    }
    [Fact]
    public void Rejects_inconsistent_shape_and_invalid_dimensions()
    {
        Assert.Throws<ArgumentException>(()=>Run(Doc with{Width=1}));
        Assert.Throws<ArgumentException>(()=>Run(Image with{Height=null}));
        Assert.Throws<ArgumentException>(()=>Run(Image with{Width=0}));
        Assert.Throws<ArgumentException>(()=>Run(Chart with{ChartPoints=0}));
        Assert.Throws<ArgumentException>(()=>Run(Doc with{Pages=null}));
    }
    [Fact]
    public void Rejects_live_mode_duplicates_and_nonfictional_declarations()
    {
        Assert.Throws<ArgumentException>(()=>Inspect("LIVE",[Doc]));
        Assert.Throws<ArgumentException>(()=>Run(Doc,Doc));
        Assert.Throws<ArgumentException>(()=>Run(Doc with{SourceId="real-source"}));
        Assert.Throws<ArgumentException>(()=>Run(Doc with{Kind=(Kind)999}));
    }
}
