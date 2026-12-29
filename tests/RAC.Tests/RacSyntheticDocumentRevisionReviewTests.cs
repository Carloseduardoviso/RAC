using RAC.Application;
using static RAC.Application.RacSyntheticDocumentRevisionReview;
namespace RAC.Tests;
public sealed class RacSyntheticDocumentRevisionReviewTests
{
    private static readonly Entry A=new("demo-1","demo-color",1,"demo-blue","demo-source-a",true);
    private static readonly Entry B=new("demo-2","demo-color",1,"demo-blue","demo-source-b",false);
    private static readonly Entry C=new("demo-3","demo-color",1,"demo-green","demo-source-c",true);
    private static Report Run(params Entry[] rows)=>Review("SYNTHETIC_ONLY",rows);
    [Fact]
    public void Repeated_value_preserves_each_source_and_declared_validation()
    {
        var r=Run(B,A);var group=Assert.Single(r.Groups);
        Assert.Equal("REPEATED_VALUE",group.Status);
        var value=Assert.Single(group.Values);Assert.Equal("demo-blue",value.Value);
        Assert.Equal(new[]{"demo-1","demo-2"},value.Evidence.Select(e=>e.Id));
        Assert.True(value.Evidence[0].DeclaredValidated);Assert.False(value.Evidence[1].DeclaredValidated);
        Assert.False(r.RecordsModified);Assert.False(r.IndependentValidationVerified);
    }
    [Fact]
    public void Conflicting_values_are_retained_without_selecting_one()
    {
        var g=Assert.Single(Run(A,B,C).Groups);
        Assert.Equal("CONFLICTING_VALUES",g.Status);Assert.Equal(2,g.Values.Count);
        Assert.Equal(3,g.Values.Sum(v=>v.Evidence.Count));
    }
    [Fact]
    public void Distinct_versions_are_not_conflicts()
    {
        var groups=Run(A,C with{Version=2}).Groups;
        Assert.Equal(2,groups.Count);Assert.All(groups,g=>Assert.Equal("SINGLE_VALUE",g.Status));
        Assert.Equal(new[]{1,2},groups.Select(g=>g.Version));
    }
    [Fact]
    public void Digest_is_stable_under_reordering_and_changes_with_provenance()
    {
        Assert.Equal(Run(A,B,C).EvidenceSha256,Run(C,B,A).EvidenceSha256);
        Assert.NotEqual(Run(A,B).EvidenceSha256,Run(A,B with{SourceId="demo-other"}).EvidenceSha256);
    }
    [Fact]
    public void Rejects_live_mode_invalid_version_nonfictional_ids_and_duplicate_evidence()
    {
        Assert.Throws<ArgumentException>(()=>Review("LIVE",[A]));
        Assert.Throws<ArgumentException>(()=>Run(A,A));
        Assert.Throws<ArgumentException>(()=>Run(A with{Version=0}));
        Assert.Throws<ArgumentException>(()=>Run(A with{Value="real-value"}));
        Assert.Throws<ArgumentException>(()=>Run(A with{SourceId="real-source"}));
    }
}
