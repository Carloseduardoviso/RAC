using RAC.Application;
using RAC.Infrastructure;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;

namespace RAC.Tests;

public sealed class RacSyntheticDocumentArchiveStoreTests:IDisposable
{
    private readonly string root=Directory.CreateTempSubdirectory("rac-document-store-").FullName;
    private static readonly Entry A=new("demo-1","demo-topic",1,"demo-a","demo-source-a",true);
    private static readonly Entry B=new("demo-2","demo-topic",1,"demo-b","demo-source-b",false);
    private static readonly Entry C=new("demo-3","demo-topic",2,"demo-c","demo-source-a",true);
    private RacSyntheticDocumentArchiveStore Store()=>new(root);
    public void Dispose()=>Directory.Delete(root,recursive:true);

    [Fact]
    public void Closed_and_reopened_store_recovers_each_immutable_snapshot()
    {
        var first=Store().Save(RacSyntheticDocumentRevisionArchive.Create([A]));
        var next=Store().Append(first,[B,C]);
        Assert.NotEqual(first,next);
        var reopened=Store();
        Assert.Single(reopened.Load(first).Entries);
        var recovered=reopened.Load(next);
        Assert.Equal(3,recovered.Entries.Count);
        Assert.Equal("CONFLICTING_VALUES",recovered.Review.Groups[0].Status);
        Assert.Equal(2,Directory.GetFiles(root).Length);
    }
    [Fact]
    public void Idempotent_saves_and_repeated_delivery_do_not_create_duplicate_files()
    {
        var store=Store();var snapshot=RacSyntheticDocumentRevisionArchive.Create([A,B]);
        var first=store.Save(snapshot);
        Assert.Equal(first,store.Save(snapshot));
        Assert.Equal(first,store.Append(first,[A,A]));
        Assert.Single(Directory.GetFiles(root));
    }
    [Fact]
    public void Conflicting_identity_does_not_modify_or_add_a_file()
    {
        var store=Store();var first=store.Save(RacSyntheticDocumentRevisionArchive.Create([A]));
        var file=Assert.Single(Directory.GetFiles(root));var bytes=File.ReadAllBytes(file);
        Assert.Throws<ArgumentException>(()=>store.Append(first,[A with{Value="demo-other"}]));
        Assert.Equal(bytes,File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(root));
    }
    [Fact]
    public void Changing_a_saved_copy_does_not_allow_reuse_or_overwrite()
    {
        var store=Store();var snapshot=RacSyntheticDocumentRevisionArchive.Create([A]);
        var first=store.Save(snapshot);var file=Assert.Single(Directory.GetFiles(root));
        File.WriteAllText(file,"incomplete fictional snapshot");
        Assert.Throws<InvalidDataException>(()=>store.Load(first));
        Assert.Throws<InvalidDataException>(()=>store.Save(snapshot));
        Assert.Equal("incomplete fictional snapshot",File.ReadAllText(file));
    }
    [Fact]
    public void Parallel_saves_of_same_snapshot_converge_on_one_immutable_file()
    {
        var one=Store();var two=Store();var snapshot=RacSyntheticDocumentRevisionArchive.Create([A,B]);
        string[] ids=new string[2];Parallel.Invoke(()=>ids[0]=one.Save(snapshot),()=>ids[1]=two.Save(snapshot));
        Assert.Equal(ids[0],ids[1]);Assert.Single(Directory.GetFiles(root));
        Assert.Equal(2,Store().Load(ids[0]).Entries.Count);
    }
    [Fact]
    public void Missing_or_invalid_snapshot_identity_is_not_inferred_from_other_files()
    {
        var store=Store();
        Assert.Throws<FileNotFoundException>(()=>store.Load(new string('A',64)));
        Assert.Throws<ArgumentException>(()=>store.Load("not-a-digest"));
        Assert.Empty(Directory.GetFiles(root));
    }
}
