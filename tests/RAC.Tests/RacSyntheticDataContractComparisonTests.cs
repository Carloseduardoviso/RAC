using RAC.Application;
using static RAC.Application.RacSyntheticDataContractComparison;
namespace RAC.Tests;

public sealed class RacSyntheticDataContractComparisonTests
{
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,80),
        Count=new("demo-count",FieldType.Integer,false,true,null);
    private static Contract Old()=>new("demo-record",1,[Label,Count]);
    private static Contract Next(params Field[] fields)=>new("demo-record",2,fields);
    private static Report Run(Contract proposed)=>Compare("SYNTHETIC_ONLY",Old(),proposed);

    [Fact]
    public void Optional_addition_and_widened_text_are_compatible_for_a_closed_new_reader()
    {
        var r=Run(Next(Label with{MaxLength=120},Count,new("demo-extra",FieldType.Boolean,false,false,null)));
        Assert.Equal("DECLARED_BACKWARD_COMPATIBLE",r.Status);
        Assert.True(r.BackwardCompatible);
        Assert.Contains(r.Changes,x=>x.FieldName=="demo-extra"&&x.Kind=="OPTIONAL_ADDED"&&!x.Breaking);
        Assert.Contains(r.Changes,x=>x.FieldName=="demo-label"&&x.Kind=="TEXT_LIMIT_WIDENED"&&!x.Breaking);
        Assert.False(r.DeploymentAuthorized);Assert.False(r.RegistryPersisted);
    }

    [Fact]
    public void Required_additions_and_removals_break_closed_reader_compatibility()
    {
        var r=Run(Next(Label,new("demo-new",FieldType.Date,true,false,null)));
        Assert.False(r.BackwardCompatible);
        Assert.Contains(r.Changes,x=>x.FieldName=="demo-count"&&x.Kind=="FIELD_REMOVED"&&x.Breaking);
        Assert.Contains(r.Changes,x=>x.FieldName=="demo-new"&&x.Kind=="REQUIRED_ADDED"&&x.Breaking);
    }

    [Fact]
    public void Optional_to_required_nullability_narrowing_and_type_change_are_breaking()
    {
        var r=Run(Next(Label,Count with{Required=true,Nullable=false,Type=FieldType.Decimal}));
        Assert.False(r.BackwardCompatible);
        Assert.Contains(r.Changes,x=>x.Kind=="NOW_REQUIRED"&&x.Breaking);
        Assert.Contains(r.Changes,x=>x.Kind=="NULLABILITY_NARROWED"&&x.Breaking);
        Assert.Contains(r.Changes,x=>x.Kind=="TYPE_CHANGED"&&x.Breaking);
    }

    [Fact]
    public void Text_limit_narrowing_rejects_previous_valid_values()
    {
        Assert.Contains(Run(Next(Label with{MaxLength=10},Count)).Changes,x=>x.Kind=="TEXT_LIMIT_NARROWED"&&x.Breaking);
        var unbounded=Old() with{Fields=[Label with{MaxLength=null},Count]};
        Assert.False(Compare("SYNTHETIC_ONLY",unbounded,Next(Label,Count)).BackwardCompatible);
    }

    [Fact]
    public void Reordered_fields_have_same_digest_and_unchanged_schema_is_compatible()
    {
        var a=Run(Next(Label,Count));
        var b=Compare("SYNTHETIC_ONLY",Old() with{Fields=[Count,Label]},Next(Count,Label));
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        Assert.Empty(a.Changes);Assert.True(a.BackwardCompatible);
        Assert.NotEqual(a.EvidenceSha256,Run(Next(Label,Count with{Required=true})).EvidenceSha256);
    }

    [Fact]
    public void Rejects_invalid_version_identity_duplicate_fields_and_nonfictional_mode()
    {
        Assert.Throws<ArgumentException>(()=>Compare("LIVE",Old(),Next(Label,Count)));
        Assert.Throws<ArgumentException>(()=>Run(Next(Label,Count) with{Version=3}));
        Assert.Throws<ArgumentException>(()=>Run(Next(Label,Count) with{Id="demo-other"}));
        Assert.Throws<ArgumentException>(()=>Run(Next(Label,Label)));
        Assert.Throws<ArgumentException>(()=>Run(Next(Label,Count with{MaxLength=4})));
        Assert.Throws<ArgumentException>(()=>Run(Next(Label with{Name="real-label"},Count)));
    }
}
