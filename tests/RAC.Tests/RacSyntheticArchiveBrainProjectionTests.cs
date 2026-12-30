using RAC.Application;
using RAC.Infrastructure;
using Archive = RAC.Application.RacSyntheticDocumentRevisionArchive;
using Query = RAC.Application.RacSyntheticDocumentArchiveQuery;
using Projection = RAC.Application.RacSyntheticArchiveBrainProjection;
using Entry = RAC.Application.RacSyntheticDocumentRevisionReview.Entry;

namespace RAC.Tests;

public sealed class RacSyntheticArchiveBrainProjectionTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("rac-doc-brain-view-").FullName;
    private static readonly DateTimeOffset At = new(2026,1,31,12,0,0,TimeSpan.Zero);
    private static readonly Entry A = new("demo-1","demo-topic",1,"demo-a","demo-source-a",true);
    private static readonly Entry B = new("demo-2","demo-topic",1,"demo-b","demo-source-b",false);
    private static readonly Entry C = new("demo-3","demo-topic",2,"demo-c","demo-source-a",false);
    public void Dispose() => Directory.Delete(directory,recursive:true);

    private static Projection.Report View(Archive.Snapshot snapshot, Query.Filter filter) =>
        Projection.Project(snapshot,filter,At.AddMinutes(-1),At.AddMinutes(1),At);

    [Fact]
    public void Archived_query_filters_source_without_hiding_competing_declarations_in_graph()
    {
        var store = new RacSyntheticDocumentArchiveStore(directory);
        var identity = store.Save(Archive.Create([A,B,C]));
        var file = Assert.Single(Directory.GetFiles(directory));
        var before = File.ReadAllBytes(file);

        var result = store.ProjectBrain(identity,new(Version:1,SourceId:"demo-source-a"),
            At.AddMinutes(-1),At.AddMinutes(1),At);

        Assert.Equal(identity,result.Query.SnapshotEvidenceSha256);
        Assert.Equal("CONFLICTING_VALUES",Assert.Single(result.Query.Groups).Status);
        Assert.Equal(2,Assert.Single(result.Query.Groups).Values.Count);
        var group = Assert.Single(result.GroupNodes);
        Assert.Equal("demo-topic",group.Topic);
        Assert.Equal(1,group.Version);
        Assert.Equal(3,result.Graph.Nodes.Count);
        Assert.Equal(2,result.Graph.Relations.Count);
        Assert.All(result.Graph.Relations,edge =>
        {
            Assert.Equal(group.NodeId,edge.FromId);
            Assert.Equal("REFERENCES",edge.Type);
            Assert.Equal(identity,edge.Provenance.OriginSha256);
            Assert.Equal("MEMORY",edge.Provenance.OriginType);
        });
        Assert.Equal(new[]{"demo-source-a","demo-source-b"},
            result.Graph.Relations.Select(x=>x.Provenance.OriginReference).Order());
        Assert.Equal(before,File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(directory));
        Assert.False(result.Graph.AuthorizationVerified);
        Assert.False(result.Graph.OriginContentVerified);
        Assert.False(result.Graph.ExecutionAuthorized);
        Assert.False(result.Graph.TradingAuthorized);
    }

    [Fact]
    public void Graph_uses_distinct_revision_and_evidence_nodes_for_each_declaration()
    {
        var result=View(Archive.Create([A,B,C]),new());
        Assert.Equal(2,result.GroupNodes.Count);
        Assert.Equal(5,result.Graph.Nodes.Count);
        Assert.Equal(3,result.Graph.Relations.Count);
        Assert.Equal(2,result.Graph.Nodes.Count(x=>x.Type=="EVENT"));
        Assert.Equal(3,result.Graph.Nodes.Count(x=>x.Type=="EVIDENCE"));
        Assert.Equal(new[]{"demo-1","demo-2","demo-3"},
            result.Graph.Relations.Select(x=>x.Provenance.SourceId).Order());
        Assert.Equal(result.Graph.Nodes.Count,result.Graph.Nodes.Select(x=>x.Id).Distinct().Count());
    }

    [Fact]
    public void Identical_snapshot_reordering_keeps_graph_digest_and_group_identity()
    {
        var first=View(Archive.Create([A,B,C]),new());
        var second=View(Archive.Create([C,B,A]),new());
        Assert.Equal(first.Graph.SnapshotSha256,second.Graph.SnapshotSha256);
        Assert.Equal(first.GroupNodes.Select(x=>x.NodeId),second.GroupNodes.Select(x=>x.NodeId));
    }

    [Fact]
    public void Empty_query_projects_no_document_or_related_scope_nodes()
    {
        var result=View(Archive.Create([A]),new(Topic:"demo-absent"));
        Assert.Empty(result.Query.Groups);
        Assert.Empty(result.GroupNodes);
        Assert.Empty(result.Graph.Nodes);
        Assert.Empty(result.Graph.Relations);
        Assert.Equal("NO_SCOPED_EVIDENCE",result.Graph.Status);
    }

    [Fact]
    public void Invalid_window_is_rejected_even_for_an_empty_query()
    {
        var snapshot=Archive.Create([A]);
        Assert.Throws<ArgumentException>(()=>Projection.Project(snapshot,new(),At,At,At));
        Assert.Throws<ArgumentException>(()=>Projection.Project(snapshot,new(Topic:"demo-absent"),
            At.AddMinutes(-2),At.AddMinutes(-1),At));
        Assert.Throws<ArgumentException>(()=>Projection.Project(snapshot,new(),At.AddMinutes(1),At.AddMinutes(2),At));
        Assert.Throws<ArgumentException>(()=>View(snapshot,new(Topic:"real-topic")));
    }

    [Fact]
    public void Existing_archive_version_remains_separate_when_conflict_is_appended()
    {
        var store=new RacSyntheticDocumentArchiveStore(directory);
        var original=store.Save(Archive.Create([A]));
        var candidate=store.Append(original,[B]);
        var oldView=store.ProjectBrain(original,new(),At.AddMinutes(-1),At.AddMinutes(1),At);
        var newView=store.ProjectBrain(candidate,new(),At.AddMinutes(-1),At.AddMinutes(1),At);
        Assert.Equal("SINGLE_VALUE",Assert.Single(oldView.Query.Groups).Status);
        Assert.Equal("CONFLICTING_VALUES",Assert.Single(newView.Query.Groups).Status);
        Assert.Single(oldView.Graph.Relations);
        Assert.Equal(2,newView.Graph.Relations.Count);
        Assert.Equal(Assert.Single(oldView.GroupNodes).NodeId,Assert.Single(newView.GroupNodes).NodeId);
        Assert.NotEqual(oldView.Graph.SnapshotSha256,newView.Graph.SnapshotSha256);
        Assert.Equal(2,Directory.GetFiles(directory).Length);
    }
    private static byte[] Export(Archive.Snapshot snapshot, Query.Filter filter)
    {
        using var stream=new MemoryStream();
        Projection.ExportJson(stream,snapshot,filter,At.AddMinutes(-1),At.AddMinutes(1),At);
        return stream.ToArray();
    }

    [Fact]
    public void Json_export_preserves_filter_conflicting_sources_and_false_authority_flags()
    {
        var snapshot=Archive.Create([A,B,C]);
        using var json=System.Text.Json.JsonDocument.Parse(Export(snapshot,new(Version:1,SourceId:"demo-source-a")));
        var root=json.RootElement;
        Assert.Equal("RAC_SYNTHETIC_ARCHIVE_BRAIN_EXPORT_V1",root.GetProperty("Schema").GetString());
        Assert.Equal("SYNTHETIC_ONLY",root.GetProperty("Scope").GetString());
        var report=root.GetProperty("Report");
        var query=report.GetProperty("Query");
        Assert.Equal(snapshot.Review.EvidenceSha256,query.GetProperty("SnapshotEvidenceSha256").GetString());
        Assert.Equal("demo-source-a",query.GetProperty("Selection").GetProperty("SourceId").GetString());
        Assert.Equal(2,query.GetProperty("Groups")[0].GetProperty("Values").GetArrayLength());
        var graph=report.GetProperty("Graph");
        Assert.Equal(2,graph.GetProperty("Relations").GetArrayLength());
        Assert.All(graph.GetProperty("Relations").EnumerateArray(),edge=>
            Assert.Equal(snapshot.Review.EvidenceSha256,edge.GetProperty("Provenance").GetProperty("OriginSha256").GetString()));
        foreach(var flag in new[]{"AuthorizationVerified","OriginContentVerified","ExecutionAuthorized","TradingAuthorized"})
            Assert.False(graph.GetProperty(flag).GetBoolean());
        Assert.False(query.GetProperty("IndependentValidationVerified").GetBoolean());
    }

    [Fact]
    public void Json_export_reproduces_direct_and_file_store_bytes_without_mutation()
    {
        var snapshot=Archive.Create([A,B,C]);
        var store=new RacSyntheticDocumentArchiveStore(directory);
        var id=store.Save(snapshot);
        var file=Assert.Single(Directory.GetFiles(directory));
        var before=File.ReadAllBytes(file);
        using var output=new MemoryStream();
        store.ExportBrainJson(id,output,new(),At.AddMinutes(-1),At.AddMinutes(1),At);
        Assert.Equal(Export(snapshot,new()),output.ToArray());
        Assert.Equal(Export(snapshot,new()),Export(Archive.Create([C,A,B]),new()));
        Assert.Equal(before,File.ReadAllBytes(file));Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Empty_json_query_preserves_scope_identity_without_inventing_graph_nodes()
    {
        using var json=System.Text.Json.JsonDocument.Parse(Export(Archive.Create([A]),new(Topic:"demo-missing")));
        var report=json.RootElement.GetProperty("Report");
        Assert.Equal(0,report.GetProperty("Query").GetProperty("Groups").GetArrayLength());
        Assert.Equal(0,report.GetProperty("GroupNodes").GetArrayLength());
        Assert.Equal("NO_SCOPED_EVIDENCE",report.GetProperty("Graph").GetProperty("Status").GetString());
        Assert.Equal(0,report.GetProperty("Graph").GetProperty("Nodes").GetArrayLength());
    }

    [Fact]
    public void Invalid_window_and_existing_output_are_rejected_before_writing()
    {
        var snapshot=Archive.Create([A]);
        using var empty=new MemoryStream();
        Assert.Throws<ArgumentException>(()=>Projection.ExportJson(empty,snapshot,new(),At,At,At));
        Assert.Equal(0L,empty.Length);
        using var existing=new MemoryStream(new byte[]{42});
        Assert.Throws<ArgumentException>(()=>Projection.ExportJson(existing,snapshot,new(),At.AddMinutes(-1),At.AddMinutes(1),At));
        Assert.Equal(new byte[]{42},existing.ToArray());
    }
    [Fact]
    public void Versioned_browser_fixture_reproduces_exact_exported_bytes()
    {
        for(DirectoryInfo? dir=new(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
        {
            var path=Path.Combine(dir.FullName,"docs","fixtures","brain-document-review-v1.json");
            if(!File.Exists(path))continue;
            Assert.Equal(File.ReadAllBytes(path),Export(Archive.Create([A,B,C]),new(SourceId:"demo-source-a")));
            return;
        }
        Assert.Fail("Versioned fictional Brain browser fixture is missing.");
    }
}