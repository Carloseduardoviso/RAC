using RAC.Application;
using RAC.Infrastructure;
using Query=RAC.Application.RacSyntheticDocumentArchiveQuery;
using Archive=RAC.Application.RacSyntheticDocumentRevisionArchive;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;

namespace RAC.Tests;

public sealed class RacSyntheticDocumentArchiveQueryTests:IDisposable
{
    private readonly string root=Directory.CreateTempSubdirectory("rac-document-query-").FullName;
    private static readonly Entry A=new("demo-1","demo-topic",1,"demo-a","demo-source-a",true);
    private static readonly Entry B=new("demo-2","demo-topic",1,"demo-b","demo-source-b",false);
    private static readonly Entry C=new("demo-3","demo-topic",2,"demo-c","demo-source-a",false);
    private RacSyntheticDocumentArchiveStore Store()=>new(root);
    public void Dispose()=>Directory.Delete(root,recursive:true);

    [Fact]
    public void Source_filter_keeps_complete_competing_group_instead_of_hiding_conflict()
    {
        var store=Store();var id=store.Save(Archive.Create([A,B,C]));
        var result=Store().Query(id,new(Topic:"demo-topic",Version:1,SourceId:"demo-source-a"));
        Assert.Equal(id,result.SnapshotEvidenceSha256);
        var group=Assert.Single(result.Groups);
        Assert.Equal("CONFLICTING_VALUES",group.Status);
        Assert.Equal(2,group.Values.Count);
        Assert.Equal(new[]{"demo-1","demo-2"},group.Values.SelectMany(x=>x.Evidence).Select(x=>x.Id).Order());
        Assert.False(result.IndependentValidationVerified);
    }
    [Fact]
    public void Topic_and_conflict_filters_are_exact_and_unknown_returns_empty()
    {
        var snapshot=Archive.Create([A,B,C]);
        Assert.Equal(2,Query.Search(snapshot,new(Topic:"demo-topic")).Groups.Count);
        Assert.Single(Query.Search(snapshot,new(ConflictsOnly:true)).Groups);
        Assert.Empty(Query.Search(snapshot,new(Topic:"demo-absent")).Groups);
        Assert.Empty(Query.Search(snapshot,new(Version:3)).Groups);
        Assert.Throws<ArgumentException>(()=>Query.Search(snapshot,new(Topic:"real-topic")));
        Assert.Throws<ArgumentException>(()=>Query.Search(snapshot,new(Version:0)));
    }
    [Fact]
    public void Compare_persisted_versions_reports_new_declarations_and_new_conflict()
    {
        var store=Store();var prior=store.Save(Archive.Create([A]));
        var next=store.Append(prior,[B,C]);
        var difference=Store().Compare(prior,next);
        Assert.True(difference.IsAppendOnly);
        Assert.Equal(new[]{"demo-2","demo-3"},difference.AddedIds);
        Assert.Empty(difference.MissingIds);
        Assert.Empty(difference.ChangedIds);
        var conflict=Assert.Single(difference.NewConflicts);
        Assert.Equal("demo-topic",conflict.Topic);Assert.Equal(1,conflict.Version);
        Assert.False(difference.RecordsModified);
        Assert.Equal(2,Directory.GetFiles(root).Length);
    }
    [Fact]
    public void Comparison_separates_missing_identity_from_changed_content()
    {
        var before=Archive.Create([A,B]);
        var after=Archive.Create([A with{SourceId="demo-source-other"},C]);
        var result=Query.Compare(before,after);
        Assert.False(result.IsAppendOnly);
        Assert.Equal(new[]{"demo-3"},result.AddedIds);
        Assert.Equal(new[]{"demo-2"},result.MissingIds);
        Assert.Equal(new[]{"demo-1"},result.ChangedIds);
    }
    [Fact]
    public void Identical_snapshot_has_no_differences_and_existing_conflict_is_not_new()
    {
        var a=Archive.Create([A,B]);
        var same=Query.Compare(a,a);
        Assert.True(same.IsAppendOnly);
        Assert.Empty(same.AddedIds);Assert.Empty(same.MissingIds);Assert.Empty(same.ChangedIds);Assert.Empty(same.NewConflicts);
        var after=Archive.Append(a,[C]);
        Assert.Empty(Query.Compare(a,after).NewConflicts);
    }
    [Fact]
    public void Read_only_queries_preserve_bytes_and_require_known_snapshot_identity()
    {
        var store=Store();var id=store.Save(Archive.Create([A,B]));
        var file=Assert.Single(Directory.GetFiles(root));var bytes=File.ReadAllBytes(file);
        _=store.Query(id,new(ConflictsOnly:true));
        _=store.Compare(id,id);
        Assert.Equal(bytes,File.ReadAllBytes(file));
        Assert.Throws<FileNotFoundException>(()=>store.Query(new string('A',64),new()));
        Assert.Single(Directory.GetFiles(root));
    }
}
