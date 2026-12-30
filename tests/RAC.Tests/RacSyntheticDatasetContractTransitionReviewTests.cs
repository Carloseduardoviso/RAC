using Inventory = RAC.Application.RacSyntheticDatasetDeclarationInventory;
using Registry = RAC.Application.RacSyntheticDataContractRegistry;
using RegistryFile = RAC.Application.RacSyntheticDataContractSnapshot;
using Archive = RAC.Application.RacSyntheticPointInTimeArchive;
using Lineage = RAC.Application.RacSyntheticDatasetLineageQuery;
using Review = RAC.Application.RacSyntheticDatasetContractTransitionReview;
using static RAC.Application.RacSyntheticDataContractComparison;
using static RAC.Application.RacPointInTimeSnapshot;

namespace RAC.Tests;

public sealed class RacSyntheticDatasetContractTransitionReviewTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-lineage-transition-").FullName;
    private static readonly DateTimeOffset At=new(2026,1,1,12,0,0,TimeSpan.Zero);
    private static readonly Inventory.Entry Card=new("DEMO-CARD",20,"DEMO-LICENSE","DEMO-SOURCE",null);
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,80);
    private static readonly Field Count=new("demo-count",FieldType.Integer,false,true,null);
    private static Contract V1()=>new("demo-record",1,[Label]);
    private static Contract V2()=>new("demo-record",2,[Label,Count]);
    private static Contract V3()=>new("demo-record",3,[Label,Count with{Required=true}]);
    private static Contract V4()=>new("demo-record",4,[Label,Count with{Required=true},new("demo-other",FieldType.Boolean,false,true,null)]);
    private static Registry.Registry Register(params Contract[] contracts)=>Registry.Build("SYNTHETIC_ONLY",contracts);
    private static DataContract Temporal()=>new("demo-dataset","demo-schema","demo-source",["demo-a"]);
    private static Lineage.Binding Map()=>new("DEMO-CARD","DEMO-SOURCE","demo-dataset","demo-source",
        "demo-schema","demo-record",1,["demo-a"]);
    private static Revision Row(DataContract contract)=>new(CreateContractHash(contract),"demo-a",1,
        At,At.AddMinutes(1),At.AddMinutes(2),new string('A',64),null);
    private static Archive.ArchivedSnapshot Snapshot()
    {
        var c=Temporal();return Archive.Create(c,[Row(c)],At.AddMinutes(10));
    }
    public void Dispose()=>Directory.Delete(directory,recursive:true);
    private static Review.Report Inspect(int? target,Registry.Registry? registry=null,Lineage.Binding? binding=null)=>
        Review.Inspect([Card],registry??Register(V1(),V2(),V3()),binding??Map(),Snapshot(),target);

    [Fact]
    public void Reopened_schema_registry_and_temporal_archive_expose_exact_adjacent_changes()
    {
        var originalRegistry=Register(V1(),V2(),V3());
        var originalArchive=Snapshot();
        var rp=Path.Combine(directory,"contracts.json");
        var ap=Path.Combine(directory,"snapshot.json");
        using(var output=new FileStream(rp,FileMode.CreateNew,FileAccess.Write))
            RegistryFile.Write(output,originalRegistry);
        using(var output=new FileStream(ap,FileMode.CreateNew,FileAccess.Write))
            Archive.Write(output,originalArchive);
        var registryBytes=File.ReadAllBytes(rp);var archiveBytes=File.ReadAllBytes(ap);
        using(var ri=File.OpenRead(rp))
        using(var ai=File.OpenRead(ap))
        {
            var registry=RegistryFile.Read(ri);
            var archive=Archive.Read(ai,originalArchive.View.SnapshotSha256);
            var report=Review.Inspect([Card],registry,Map(),archive,3);
            Assert.Equal("DECLARED_CHAIN_HAS_BREAKING_CHANGE",report.Status);
            Assert.Equal(1,report.BreakingTransitions);
            Assert.Equal(1,report.Lineage.SelectedContract.Version);
            Assert.Equal(3,report.TargetContract!.Version);
            Assert.Equal(new[]{1,2},report.Transitions.Select(x=>x.FromVersion));
            Assert.Equal(new[]{2,3},report.Transitions.Select(x=>x.ToVersion));
            Assert.Equal(registry.Transitions.Select(x=>x.Comparison.EvidenceSha256),
                report.Transitions.Select(x=>x.Comparison.EvidenceSha256));
            Assert.Contains(report.Transitions[1].Comparison.Changes,x=>x.Kind=="NOW_REQUIRED"&&x.Breaking);
            Assert.False(report.RuntimeCompatibilityVerified);
            Assert.False(report.DeploymentAuthorized);
            Assert.False(report.SchemaActivated);
        }
        Assert.Equal(registryBytes,File.ReadAllBytes(rp));
        Assert.Equal(archiveBytes,File.ReadAllBytes(ap));
    }

    [Fact]
    public void Exact_forward_version_and_same_declaration_have_distinct_status()
    {
        var compatible=Inspect(2);var same=Inspect(1);
        Assert.Equal("DECLARED_CHAIN_COMPATIBLE",compatible.Status);
        Assert.Equal(0,compatible.BreakingTransitions);
        Assert.Single(compatible.Transitions);
        Assert.Equal("SAME_DECLARATION",same.Status);
        Assert.Equal(0,same.BreakingTransitions);
        Assert.Empty(same.Transitions);
        Assert.NotEqual(same.EvidenceSha256,compatible.EvidenceSha256);
    }

    [Fact]
    public void Missing_target_is_unknown_without_latest_fallback_or_zero()
    {
        var absent=Inspect(null);var missing=Inspect(4);
        Assert.Equal("TARGET_UNDECLARED",absent.Status);
        Assert.Null(absent.RequestedTargetVersion);
        Assert.Null(absent.TargetContract);
        Assert.Null(absent.BreakingTransitions);
        Assert.Empty(absent.Transitions);
        Assert.Equal("TARGET_VERSION_UNAVAILABLE",missing.Status);
        Assert.Equal(4,missing.RequestedTargetVersion);
        Assert.Null(missing.TargetContract);
        Assert.Null(missing.BreakingTransitions);
        Assert.Empty(missing.Transitions);
        Assert.NotEqual(absent.EvidenceSha256,missing.EvidenceSha256);
    }

    [Fact]
    public void Future_registry_versions_and_late_capture_do_not_change_selected_interval_proof()
    {
        var c=Temporal();var row=Row(c);
        var before=Inspect(2,Register(V1(),V2()));
        var future=row with{Version=2,PublishedUtc=At.AddMinutes(3),CapturedUtc=At.AddMinutes(12),
            PayloadSha256=new string('B',64),PreviousRevisionSha256=CreateRevisionHash(row)};
        var registry=Register(V1(),V2(),V3(),V4(),new Contract("demo-unrelated",1,[Label]));
        var replay=Review.Inspect([Card],registry,Map(),Archive.Create(c,[row,future],At.AddMinutes(10)),2);
        Assert.Equal(before.EvidenceSha256,replay.EvidenceSha256);
        Assert.Equal(before.Lineage.EvidenceSha256,replay.Lineage.EvidenceSha256);
        var later=Review.Inspect([Card],registry,Map(),Archive.Create(c,[row,future],At.AddMinutes(12)),2);
        Assert.NotEqual(before.EvidenceSha256,later.EvidenceSha256);
    }

    [Fact]
    public void Transition_digest_binds_intermediate_declaration_even_with_same_endpoints()
    {
        var first=Inspect(3);
        var alternate=Inspect(3,Register(V1(),V2() with{Fields=[Label,Count with{Required=true}]},V3()));
        Assert.Equal(first.Lineage.EvidenceSha256,alternate.Lineage.EvidenceSha256);
        Assert.Equal(first.TargetContract!.Fields,alternate.TargetContract!.Fields);
        Assert.Equal(first.Status,alternate.Status);
        Assert.Equal(first.BreakingTransitions,alternate.BreakingTransitions);
        Assert.NotEqual(first.Transitions[0].Comparison.EvidenceSha256,alternate.Transitions[0].Comparison.EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256,alternate.EvidenceSha256);
    }

    [Fact]
    public void Selected_historical_version_excludes_earlier_transitions_and_rejects_reverse()
    {
        var report=Inspect(3,binding:Map() with{ContractVersion=2});
        Assert.Equal(2,report.Lineage.SelectedContract.Version);
        Assert.Equal(2,Assert.Single(report.Transitions).FromVersion);
        Assert.Throws<ArgumentException>(()=>Inspect(1,binding:Map() with{ContractVersion=2}));
        Assert.Throws<ArgumentException>(()=>Inspect(0));
        Assert.Throws<ArgumentException>(()=>Inspect(1000001));
        Assert.Throws<ArgumentException>(()=>Inspect(3,binding:Map() with{TemporalSourceId="demo-other"}));
    }
}