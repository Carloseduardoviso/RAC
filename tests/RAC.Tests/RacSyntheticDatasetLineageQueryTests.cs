using Inventory = RAC.Application.RacSyntheticDatasetDeclarationInventory;
using Registry = RAC.Application.RacSyntheticDataContractRegistry;
using Archive = RAC.Application.RacSyntheticPointInTimeArchive;
using Lineage = RAC.Application.RacSyntheticDatasetLineageQuery;
using static RAC.Application.RacSyntheticDataContractComparison;
using static RAC.Application.RacPointInTimeSnapshot;

namespace RAC.Tests;

public sealed class RacSyntheticDatasetLineageQueryTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-lineage-").FullName;
    private static readonly DateTimeOffset At=new(2026,1,1,12,0,0,TimeSpan.Zero);
    private static readonly Inventory.Entry Card=new("DEMO-DATA-CARD",20,"DEMO-LICENSE","DEMO-ORIGIN",null);
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,80);
    private static readonly Field Count=new("demo-count",FieldType.Integer,false,true,null);
    private static Contract ContractV1()=>new("demo-record",1,[Label]);
    private static Contract ContractV2()=>new("demo-record",2,[Label,Count]);
    private static Registry.Registry Register(params Contract[] contracts)=>Registry.Build("SYNTHETIC_ONLY",contracts);
    private static DataContract Temporal()=>new("demo-dataset","demo-schema-v1","demo-source",["demo-b","demo-a"]);
    private static Lineage.Binding Map()=>new("DEMO-DATA-CARD","DEMO-ORIGIN","demo-dataset","demo-source",
        "demo-schema-v1","demo-record",1,["demo-b","demo-a"]);
    private static Revision Row(DataContract contract,string key,char value)=>new(CreateContractHash(contract),key,1,
        At,At.AddMinutes(1),At.AddMinutes(2),new string(value,64),null);
    private static Revision[] Rows(DataContract contract)=>[Row(contract,"demo-a",'A'),Row(contract,"demo-b",'B')];
    private static Archive.ArchivedSnapshot Snapshot()
    {
        var c=Temporal();return Archive.Create(c,Rows(c),At.AddMinutes(10));
    }
    public void Dispose()=>Directory.Delete(directory,recursive:true);
    private static Lineage.Report Inspect(Lineage.Binding binding,Registry.Registry? registry=null,
        IReadOnlyList<Inventory.Entry>? catalog=null)=>Lineage.Inspect(catalog??[Card],
            registry??Register(ContractV1(),ContractV2()),binding,Snapshot());

    [Fact]
    public void Reopened_temporal_archive_links_exact_catalog_card_and_schema_version()
    {
        var archive=Snapshot();var path=Path.Combine(directory,"snapshot.json");
        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
            Archive.Write(output,archive);
        var original=File.ReadAllBytes(path);
        using(var input=File.OpenRead(path))
        {
            var reopened=Archive.Read(input,archive.View.SnapshotSha256);
            var report=Lineage.Inspect([Card],Register(ContractV1(),ContractV2()),Map(),reopened);
            Assert.Equal(Card,report.Card);
            Assert.Equal(1,report.CardSummary.DatasetCount);
            Assert.Equal(1,report.CardSummary.MissingReviewCount);
            Assert.Equal("demo-record",report.SelectedContract.Id);
            Assert.Equal(1,report.SelectedContract.Version);
            Assert.Equal("demo-schema-v1",report.Binding.SchemaId);
            Assert.Equal("DEMO-ORIGIN",report.Binding.CatalogSourceReference);
            Assert.Equal("demo-source",report.Binding.TemporalSourceId);
            Assert.Equal(archive.View.SnapshotSha256,report.Archive.View.SnapshotSha256);
            Assert.Equal(new[]{"demo-a","demo-b"},report.Binding.RequiredKeys);
            Assert.Equal(64,report.SelectedContractSha256.Length);
            Assert.Equal(64,report.EvidenceSha256.Length);
            Assert.False(report.CardSummary.SourceAuthenticated);
            Assert.False(report.CardSummary.TrainingAuthorized);
            Assert.False(report.Archive.View.SourceAuthenticityVerified);
            Assert.False(report.Archive.View.HistoricalCompletenessVerified);
        }
        Assert.Equal(original,File.ReadAllBytes(path));
    }

    [Fact]
    public void New_registry_version_and_future_revision_leave_old_proof_identical()
    {
        var c=Temporal();var rows=Rows(c);
        var early=Lineage.Inspect([Card],Register(ContractV1()),Map(),Archive.Create(c,rows,At.AddMinutes(10)));
        var future=rows[0] with{Version=2,PublishedUtc=At.AddMinutes(3),CapturedUtc=At.AddMinutes(12),
            PayloadSha256=new string('C',64),PreviousRevisionSha256=CreateRevisionHash(rows[0])};
        var laterRegistry=Register(ContractV1(),ContractV2(),new Contract("demo-other",1,[Label]));
        var extraCard=new Inventory.Entry("DEMO-OTHER",1,null,null,null);
        var replay=Lineage.Inspect([extraCard,Card],laterRegistry,Map(),
            Archive.Create(c,[..rows,future],At.AddMinutes(10)));
        Assert.Equal(early.SelectedContractSha256,replay.SelectedContractSha256);
        Assert.Equal(early.EvidenceSha256,replay.EvidenceSha256);
        var later=Lineage.Inspect([Card],laterRegistry,Map(),Archive.Create(c,[..rows,future],At.AddMinutes(12)));
        Assert.NotEqual(early.EvidenceSha256,later.EvidenceSha256);
        Assert.Equal(early.SelectedContractSha256,later.SelectedContractSha256);
    }

    [Fact]
    public void Exact_registry_lookup_never_falls_back_to_latest_or_another_id()
    {
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{ContractVersion=3}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{ContractId="demo-missing"}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{ContractId="DEMO-RECORD"}));
    }

    [Fact]
    public void Explicit_catalog_source_schema_and_dataset_links_must_all_match()
    {
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{CatalogDatasetId="DEMO-OTHER"}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{CatalogDatasetId="demo-data-card"}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{CatalogSourceReference="DEMO-OTHER"}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{TemporalDatasetId="demo-other"}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{TemporalSourceId="demo-other"}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{SchemaId="demo-schema-v2"}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map(),catalog:[Card with{SourceReference=null}]));
        Assert.Throws<ArgumentException>(()=>Inspect(Map(),catalog:[Card,Card]));
    }

    [Fact]
    public void Required_key_mapping_is_exact_deduplicated_and_order_independent()
    {
        var one=Inspect(Map());var two=Inspect(Map() with{RequiredKeys=["demo-a","demo-b"]});
        Assert.Equal(one.EvidenceSha256,two.EvidenceSha256);
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{RequiredKeys=["demo-a"]}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{RequiredKeys=["demo-a","demo-b","demo-c"]}));
        Assert.Throws<ArgumentException>(()=>Inspect(Map() with{RequiredKeys=["demo-a","demo-a"]}));
    }

    [Fact]
    public void Selected_schema_content_and_catalog_card_metadata_are_bound_to_proof()
    {
        var original=Inspect(Map());
        var changed=Inspect(Map(),Register(new Contract("demo-record",1,[Label with{MaxLength=40}])));
        Assert.NotEqual(original.SelectedContractSha256,changed.SelectedContractSha256);
        Assert.NotEqual(original.EvidenceSha256,changed.EvidenceSha256);
        Assert.NotEqual(original.EvidenceSha256,Inspect(Map(),catalog:[Card with{DeclaredRows=21}]).EvidenceSha256);
        var version2=Inspect(Map() with{ContractVersion=2});
        Assert.Equal(2,version2.SelectedContract.Version);
        Assert.NotEqual(original.SelectedContractSha256,version2.SelectedContractSha256);
    }
}