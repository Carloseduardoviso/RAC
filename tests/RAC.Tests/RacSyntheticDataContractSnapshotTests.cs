using System.Text;
using RAC.Application;
using static RAC.Application.RacSyntheticDataContractComparison;

namespace RAC.Tests;

public sealed class RacSyntheticDataContractSnapshotTests
{
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,80);
    private static readonly Field Count=new("demo-count",FieldType.Integer,false,true,null);
    private static Contract V(int version,params Field[] fields)=>new("demo-record",version,fields);
    private static RacSyntheticDataContractRegistry.Registry Example()=>
        RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",[V(1,Label),V(2,Label,Count),V(3,Label,Count with{Required=true})]);

    [Fact]
    public void Written_snapshot_can_be_reopened_from_a_disposable_file()
    {
        var registry=Example();
        var file=Path.Combine(Path.GetTempPath(),"rac-contract-demo-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write))
                RacSyntheticDataContractSnapshot.Write(output,registry);
            using var input=File.OpenRead(file);
            var restored=RacSyntheticDataContractSnapshot.Read(input);
            Assert.Equal(registry.EvidenceSha256,restored.EvidenceSha256);
            Assert.Equal(3,restored.Latest("demo-record")!.Version);
            Assert.Equal(2,restored.Transitions.Count);
            Assert.False(restored.Transitions.Last().Comparison.BackwardCompatible);
            Assert.False(restored.RuntimeChanged);
            Assert.False(restored.DeploymentAuthorized);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Canonical_snapshot_is_identical_after_restore()
    {
        using var bytes=new MemoryStream();
        RacSyntheticDataContractSnapshot.Write(bytes,Example());
        bytes.Position=0;
        var restored=RacSyntheticDataContractSnapshot.Read(bytes);
        using var next=new MemoryStream();
        RacSyntheticDataContractSnapshot.Write(next,restored);
        Assert.Equal(bytes.ToArray(),next.ToArray());
    }

    [Fact]
    public void Snapshot_retains_initial_version_and_alternative_contracts()
    {
        var registry=RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",
            [V(1,Label,Count),new("demo-other",1,[Count])]);
        using var bytes=new MemoryStream();
        RacSyntheticDataContractSnapshot.Write(bytes,registry);
        bytes.Position=0;
        var restored=RacSyntheticDataContractSnapshot.Read(bytes);
        Assert.Equal(2,restored.Contracts.Count);
        Assert.Equal(80,restored.Find("demo-record",1)!.Fields.Single(x=>x.Name=="demo-label").MaxLength);
        Assert.NotNull(restored.Find("demo-other",1));
        Assert.Empty(restored.Transitions);
    }

    [Fact]
    public void Snapshot_rejects_an_accidentally_changed_field_value()
    {
        using var bytes=new MemoryStream();
        RacSyntheticDataContractSnapshot.Write(bytes,Example());
        var changed=Encoding.UTF8.GetString(bytes.ToArray()).Replace("\"MaxLength\":80","\"MaxLength\":81");
        Assert.NotEqual(Encoding.UTF8.GetString(bytes.ToArray()),changed);
        using var input=new MemoryStream(Encoding.UTF8.GetBytes(changed));
        Assert.Throws<InvalidDataException>(()=>RacSyntheticDataContractSnapshot.Read(input));
    }

    [Fact]
    public void Snapshot_rejects_incomplete_file()
    {
        using var bytes=new MemoryStream();
        RacSyntheticDataContractSnapshot.Write(bytes,Example());
        using var incomplete=new MemoryStream(bytes.ToArray()[..^1]);
        Assert.Throws<InvalidDataException>(()=>RacSyntheticDataContractSnapshot.Read(incomplete));
    }

    [Fact]
    public void Snapshot_does_not_close_the_callers_stream()
    {
        using var bytes=new MemoryStream();
        RacSyntheticDataContractSnapshot.Write(bytes,Example());
        Assert.True(bytes.CanWrite);
        bytes.Position=0;
        _=RacSyntheticDataContractSnapshot.Read(bytes);
        Assert.True(bytes.CanRead);
    }
}
