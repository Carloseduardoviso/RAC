using RAC.Application;
using static RAC.Application.RacSyntheticDataContractComparison;

namespace RAC.Tests;

public sealed class RacSyntheticDataContractRegistryTests
{
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,80);
    private static readonly Field Count=new("demo-count",FieldType.Integer,false,true,null);
    private static Contract V(int version,params Field[] fields)=>new("demo-record",version,fields);
    private static RacSyntheticDataContractRegistry.Registry Build(params Contract[] contracts)=>
        RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",contracts);

    [Fact]
    public void Registry_lists_distinct_contracts_and_exact_versions_in_order()
    {
        var registry=Build(V(2,Label,Count),new("demo-other",1,[Count]),V(1,Label));
        Assert.Equal(new[]{"demo-other","demo-record","demo-record"},registry.Contracts.Select(c=>c.Id));
        Assert.Equal(new[]{1,1,2},registry.Contracts.Select(c=>c.Version));
        Assert.Equal(2,registry.Latest("demo-record")!.Version);
        Assert.Equal(1,registry.Find("demo-record",1)!.Version);
        Assert.Null(registry.Find("demo-record",3));
        Assert.Null(registry.Latest("demo-unknown"));
        Assert.False(registry.RuntimeChanged);
        Assert.False(registry.DeploymentAuthorized);
    }

    [Fact]
    public void Registry_exposes_adjacent_changes_and_retains_incompatible_history()
    {
        var registry=Build(V(1,Label),V(2,Label,Count),V(3,Label,Count with{Required=true}));
        Assert.Equal(2,registry.Transitions.Count);
        Assert.True(registry.Transitions[0].Comparison.BackwardCompatible);
        Assert.False(registry.Transitions[1].Comparison.BackwardCompatible);
        Assert.Equal(3,registry.Transitions[1].ToVersion);
        Assert.False(registry.AllTransitionsBackwardCompatible);
    }

    [Fact]
    public void Registry_digest_is_independent_of_declaration_and_field_order()
    {
        var first=Build(V(1,Label,Count),V(2,Label,Count));
        var second=Build(V(2,Count,Label),V(1,Count,Label));
        Assert.Equal(first.EvidenceSha256,second.EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256,Build(V(1,Label,Count),V(2,Label,Count with{Required=true})).EvidenceSha256);
    }

    [Fact]
    public void Registry_rejects_duplicate_version_or_missing_history()
    {
        Assert.Throws<ArgumentException>(()=>Build(V(1,Label),V(1,Label)));
        Assert.Throws<ArgumentException>(()=>Build(V(1,Label),V(3,Label)));
        Assert.Throws<ArgumentException>(()=>Build(V(2,Label)));
        Assert.Throws<ArgumentException>(()=>Build());
    }

    [Fact]
    public void Registry_validates_an_initial_declaration_without_a_second_version()
    {
        Assert.Throws<ArgumentException>(()=>Build(V(1,Label,Label)));
        Assert.Throws<ArgumentException>(()=>Build(V(1,Count with{MaxLength=12})));
        Assert.Throws<ArgumentException>(()=>RacSyntheticDataContractRegistry.Build("LIVE",[V(1,Label)]));
        Assert.True(Build(V(1,Label)).AllTransitionsBackwardCompatible);
    }

    [Fact]
    public void Registry_snapshot_is_not_changed_when_original_field_array_is_edited()
    {
        Field[] fields=[Label,Count];
        var registry=Build(V(1,fields));
        fields[0]=Label with{MaxLength=12};
        Assert.Equal(80,registry.Find("demo-record",1)!.Fields.Single(f=>f.Name=="demo-label").MaxLength);
    }
}
