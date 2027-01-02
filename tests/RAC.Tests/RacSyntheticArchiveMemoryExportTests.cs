using System.Text;
using System.Text.Json;
using RAC.Application;
using RAC.Infrastructure;
using Archive = RAC.Application.RacSyntheticDocumentRevisionArchive;
using Query = RAC.Application.RacSyntheticDocumentArchiveQuery;
using Entry = RAC.Application.RacSyntheticDocumentRevisionReview.Entry;
using Projection = RAC.Application.RacSyntheticArchiveMemoryConsolidation;

namespace RAC.Tests;

public sealed class RacSyntheticArchiveMemoryExportTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-memory-json-").FullName;
    private static readonly DateTimeOffset At=new(2026,1,31,12,0,0,TimeSpan.Zero);
    private static readonly Entry A=new("demo-a","demo-topic",1,"demo-value-a","demo-source-a",true);
    private static readonly Entry B=new("demo-b","demo-topic",1,"demo-value-b","demo-source-b",true);
    private static readonly Entry C=new("demo-c","demo-topic",2,"demo-value-c","demo-source-a",true);
    private static readonly Entry D=new("demo-d","demo-topic",2,"demo-value-c","demo-source-b",false);
    public void Dispose()=>Directory.Delete(directory,recursive:true);

    private static byte[] Export(Archive.Snapshot snapshot,Query.Filter filter)
    {
        using var output=new MemoryStream();
        Projection.ExportJson(output,snapshot,filter,At.AddMinutes(-1),At.AddMinutes(1),At);
        return output.ToArray();
    }

    [Fact]
    public void Versioned_memory_fixture_reproduces_exact_consolidation_export_bytes()
    {
        var bytes=Export(Archive.Create([A,B,C,D]),new(SourceId:"demo-source-a"));
        for(DirectoryInfo? dir=new(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
        {
            var path=Path.Combine(dir.FullName,"docs","fixtures","brain-memory-review-v1.json");
            if(!File.Exists(path))continue;
            Assert.Equal(File.ReadAllBytes(path),bytes);
            return;
        }
        Assert.Fail("Fictional fixture missing; exact generated Base64: "+Convert.ToBase64String(bytes));
    }

    [Fact]
    public void Export_preserves_actual_snapshot_and_conflict_without_raw_values_or_authority()
    {
        var snapshot=Archive.Create([A,B,C,D]);
        var filter=new Query.Filter(SourceId:"demo-source-a");
        var expected=Projection.Consolidate(snapshot,filter,At.AddMinutes(-1),At.AddMinutes(1),At);
        var bytes=Export(snapshot,filter);
        var text=Encoding.UTF8.GetString(bytes);
        using var json=JsonDocument.Parse(bytes);
        var root=json.RootElement;
        Assert.Equal("RAC_SYNTHETIC_ARCHIVE_MEMORY_EXPORT_V1",root.GetProperty("Schema").GetString());
        Assert.Equal("SYNTHETIC_ONLY",root.GetProperty("Scope").GetString());
        Assert.Equal(snapshot.Review.EvidenceSha256,root.GetProperty("ArchiveEvidenceSha256").GetString());
        Assert.Equal("demo-source-a",root.GetProperty("Selection").GetProperty("SourceId").GetString());
        var report=root.GetProperty("Report");
        Assert.Equal(expected.SnapshotSha256,report.GetProperty("SnapshotSha256").GetString());
        Assert.Equal("PARTIAL_QUARANTINED",report.GetProperty("Status").GetString());
        Assert.Equal("CONTRADICTORY_CLAIM",report.GetProperty("Reasons")[0].GetString());
        var claim=Assert.Single(report.GetProperty("Claims").EnumerateArray());
        Assert.Equal(0,claim.GetProperty("EvidenceDigests").GetArrayLength());
        Assert.Equal(snapshot.Review.EvidenceSha256,claim.GetProperty("HypothesisDigests")[0].GetString());
        foreach(var flag in new[]{"OriginVerified","AuthorizationVerified","PromotionAuthorized","ExecutionAuthorized","TradingAuthorized"})
            Assert.False(report.GetProperty(flag).GetBoolean());
        foreach(var raw in new[]{"demo-value-a","demo-value-b","demo-value-c","demo-topic"})
            Assert.DoesNotContain(raw,text);
        Assert.Equal(bytes,Export(Archive.Create([D,C,B,A]),filter));
    }

    [Fact]
    public void Local_store_export_reuses_bytes_without_mutating_archive_and_rejects_existing_destination()
    {
        var snapshot=Archive.Create([A,B,C,D]);
        var store=new RacSyntheticDocumentArchiveStore(directory);
        var id=store.Save(snapshot);
        var file=Assert.Single(Directory.GetFiles(directory));
        var before=File.ReadAllBytes(file);
        using var output=new MemoryStream();
        store.ExportMemoryJson(id,output,new(),At.AddMinutes(-1),At.AddMinutes(1),At);
        Assert.Equal(Export(snapshot,new()),output.ToArray());
        Assert.Equal(before,File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(directory));
        using var existing=new MemoryStream(new byte[]{42});
        Assert.Throws<ArgumentException>(()=>Projection.ExportJson(existing,snapshot,new(),At.AddMinutes(-1),At.AddMinutes(1),At));
        Assert.Equal(new byte[]{42},existing.ToArray());
        using var empty=new MemoryStream();
        Assert.Throws<ArgumentException>(()=>Projection.ExportJson(empty,snapshot,new(),At,At,At));
        Assert.Equal(0L,empty.Length);
    }
}
