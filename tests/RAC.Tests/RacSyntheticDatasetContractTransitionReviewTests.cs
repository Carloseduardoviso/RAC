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

    private static byte[] Export(int? target, Registry.Registry? registry=null)
    {
        using var output=new MemoryStream();
        Review.ExportJson(output,[Card],registry??Register(V1(),V2(),V3()),Map(),Snapshot(),target);
        return output.ToArray();
    }

    [Fact]
    public void Json_export_preserves_lineage_versions_changes_and_no_authority()
    {
        using var json=System.Text.Json.JsonDocument.Parse(Export(3));
        var r=json.RootElement;
        var report=Inspect(3);
        Assert.Equal("RAC_SYNTHETIC_DATASET_TRANSITION_EXPORT_V1",r.GetProperty("Schema").GetString());
        Assert.Equal("SYNTHETIC_ONLY",r.GetProperty("Scope").GetString());
        Assert.Equal("DEMO-CARD",r.GetProperty("Card").GetProperty("DatasetId").GetString());
        Assert.Equal("demo-dataset",r.GetProperty("Binding").GetProperty("TemporalDatasetId").GetString());
        Assert.Equal(1,r.GetProperty("SelectedContract").GetProperty("Version").GetInt32());
        Assert.Equal(3,r.GetProperty("TargetContract").GetProperty("Version").GetInt32());
        Assert.Equal(report.Lineage.Archive.View.SnapshotSha256,
            r.GetProperty("ArchiveSummary").GetProperty("SnapshotSha256").GetString());
        Assert.Equal(1,r.GetProperty("ArchiveSummary").GetProperty("SelectedKeyCount").GetInt32());
        Assert.Equal(1,r.GetProperty("BreakingTransitions").GetInt32());
        Assert.Equal(2,r.GetProperty("Transitions").GetArrayLength());
        Assert.Equal("NOW_REQUIRED",r.GetProperty("Transitions")[1].GetProperty("Comparison").GetProperty("Changes")[0].GetProperty("Kind").GetString());
        Assert.Equal(report.EvidenceSha256,r.GetProperty("EvidenceSha256").GetString());
        Assert.Equal(report.Lineage.EvidenceSha256,r.GetProperty("LineageEvidenceSha256").GetString());
        foreach(var flag in new[]{"SourceAuthenticityVerified","HistoricalCompletenessVerified","RuntimeCompatibilityVerified",
            "DeploymentAuthorized","SchemaActivated","TrainingAuthorized","ExecutionAuthorized","TradingAuthorized"})
            Assert.False(r.GetProperty(flag).GetBoolean());
        Assert.False(r.TryGetProperty("Archive",out _));
        Assert.False(r.GetProperty("ArchiveSummary").TryGetProperty("Rows",out _));
    }

    [Theory]
    [InlineData(null,"TARGET_UNDECLARED")]
    [InlineData(4,"TARGET_VERSION_UNAVAILABLE")]
    public void Unknown_target_exports_null_not_zero_or_latest(int? target,string status)
    {
        using var json=System.Text.Json.JsonDocument.Parse(Export(target));
        var r=json.RootElement;
        Assert.Equal(status,r.GetProperty("Status").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null,r.GetProperty("TargetContract").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null,r.GetProperty("BreakingTransitions").ValueKind);
        Assert.Equal(0,r.GetProperty("Transitions").GetArrayLength());
        using var same=System.Text.Json.JsonDocument.Parse(Export(1));
        Assert.Equal(0,same.RootElement.GetProperty("BreakingTransitions").GetInt32());
    }

    [Fact]
    public void Export_is_canonical_and_preserves_destination_when_rejected()
    {
        Assert.Equal(Export(3),Export(3,Register(V3(),V1(),V2())));
        using var empty=new MemoryStream();
        Assert.Throws<ArgumentException>(()=>Review.ExportJson(empty,[Card],Register(V1()),Map(),Snapshot(),0));
        Assert.Equal(0L,empty.Length);
        using var existing=new MemoryStream(new byte[]{42});
        Assert.Throws<ArgumentException>(()=>Review.ExportJson(existing,[Card],Register(V1()),Map(),Snapshot(),1));
        Assert.Equal(new byte[]{42},existing.ToArray());
    }

    [Fact]
    public void Browser_fixture_reproduces_existing_review_export_byte_for_byte()
    {
        for(DirectoryInfo? dir=new(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
        {
            var path=Path.Combine(dir.FullName,"docs","fixtures","dataset-contract-transition-v1.json");
            if(!File.Exists(path))continue;
            Assert.Equal(File.ReadAllBytes(path),Export(3));
            return;
        }
        Assert.Fail("Versioned fictional transition browser fixture is missing.");
    }
}