using System.Text;
using RAC.Application;
using Archive=RAC.Application.RacSyntheticDocumentRevisionArchive;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;

namespace RAC.Tests;

public sealed class RacSyntheticDocumentRevisionArchiveTests
{
    private static readonly Entry A=new("demo-1","demo-topic",1,"demo-a","demo-source-a",true);
    private static readonly Entry B=new("demo-2","demo-topic",1,"demo-b","demo-source-b",false);
    private static readonly Entry C=new("demo-3","demo-topic",2,"demo-b","demo-source-a",true);
    private static Archive.Snapshot Create(params Entry[] entries)=>Archive.Create(entries);
    private static byte[] Bytes(Archive.Snapshot snapshot)
    {
        using var stream=new MemoryStream();Archive.Write(stream,snapshot);return stream.ToArray();
    }
    [Fact]
    public void Disposable_file_round_trip_preserves_revision_conflicts_and_provenance()
    {
        var input=Create(A,B,C);
        var file=Path.Combine(Path.GetTempPath(),"rac-document-demo-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write))Archive.Write(output,input);
            using var stream=File.OpenRead(file);var read=Archive.Read(stream);
            Assert.Equal(input.Entries,read.Entries);
            Assert.Equal(input.Review.EvidenceSha256,read.Review.EvidenceSha256);
            Assert.Equal("CONFLICTING_VALUES",read.Review.Groups[0].Status);
            Assert.Equal(2,read.Review.Groups.Count);
            Assert.False(read.Review.IndependentValidationVerified);
        }
        finally{File.Delete(file);}
    }
    [Fact]
    public void Append_is_immutable_preserves_competing_values_and_adds_new_version()
    {
        var before=Create(A);
        var after=Archive.Append(before,[B,C]);
        Assert.Single(before.Entries);
        Assert.Equal(3,after.Entries.Count);
        Assert.Equal("CONFLICTING_VALUES",after.Review.Groups[0].Status);
        Assert.Equal(2,after.Review.Groups[1].Version);
        Assert.NotEqual(before.Review.EvidenceSha256,after.Review.EvidenceSha256);
    }
    [Fact]
    public void Identical_redelivery_is_idempotent_but_same_id_conflict_is_rejected()
    {
        var before=Create(A,B);
        Assert.Equal(Bytes(before),Bytes(Archive.Append(before,[A,A,B])));
        Assert.Throws<ArgumentException>(()=>Archive.Append(before,[A with {Value="demo-other"}]));
        Assert.Equal(2,before.Entries.Count);
    }
    [Fact]
    public void Archive_identity_is_order_independent_and_canonical_on_reopen()
    {
        var bytes=Bytes(Create(C,B,A));
        Assert.Equal(bytes,Bytes(Create(A,B,C)));
        using var stream=new MemoryStream(bytes);
        Assert.Equal(bytes,Bytes(Archive.Read(stream)));
        Assert.True(stream.CanRead);
    }
    [Fact]
    public void Changed_or_incomplete_snapshot_does_not_restore()
    {
        var bytes=Bytes(Create(A,B));
        var text=Encoding.UTF8.GetString(bytes).Replace("demo-source-a","demo-source-x");
        using var changed=new MemoryStream(Encoding.UTF8.GetBytes(text));
        using var truncated=new MemoryStream(bytes[..^1]);
        Assert.Throws<InvalidDataException>(()=>Archive.Read(changed));
        Assert.Throws<InvalidDataException>(()=>Archive.Read(truncated));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Existing_destination_is_never_overwritten_or_appended(bool append)
    {
        var prior=Bytes(Create(A));
        using var output=new MemoryStream();
        output.Write(prior);
        output.Position=append?output.Length:0;
        var expectedPosition=output.Position;
        Assert.Throws<ArgumentException>(()=>Archive.Write(output,Create(A,B)));
        Assert.Equal(expectedPosition,output.Position);
        Assert.Equal(prior,output.ToArray());
        using var original=new MemoryStream(output.ToArray());
        Assert.Equal(A,Assert.Single(Archive.Read(original).Entries));
    }

    [Fact]
    public void Empty_destination_with_nonzero_position_is_rejected_without_padding()
    {
        using var output=new MemoryStream();
        output.Position=1;
        Assert.Throws<ArgumentException>(()=>Archive.Write(output,Create(A)));
        Assert.Equal(0L,output.Length);
        Assert.Equal(1L,output.Position);
    }

    [Fact]
    public void Unknown_or_unbounded_entries_are_not_archived()
    {
        Assert.Throws<ArgumentException>(()=>Create());
        Assert.Throws<ArgumentException>(()=>Create(A with {SourceId="real-source"}));
        Assert.Throws<ArgumentException>(()=>Archive.Append(Create(A),[B with {Version=0}]));
        using var output=new MemoryStream();Archive.Write(output,Create(A));
        Assert.True(output.CanWrite);
    }
}
