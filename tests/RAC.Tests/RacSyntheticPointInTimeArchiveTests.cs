using Archive = RAC.Application.RacSyntheticPointInTimeArchive;
using static RAC.Application.RacPointInTimeSnapshot;

namespace RAC.Tests;

public sealed class RacSyntheticPointInTimeArchiveTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-pit-archive-").FullName;
    private static readonly DateTimeOffset At=new(2026,1,1,12,0,0,TimeSpan.Zero);
    private static string D(char c)=>new(c,64);
    private static DataContract Contract()=>new("demo-dataset","demo-schema-v1","demo-source",["demo-b","demo-a"]);
    private static Revision[] Rows(DataContract contract)=>
        [new(CreateContractHash(contract),"demo-a",1,At,At.AddMinutes(1),At.AddMinutes(2),D('A'),null),
         new(CreateContractHash(contract),"demo-b",1,At,At.AddMinutes(1),At.AddMinutes(2),D('B'),null)];
    private static Revision Correction(Revision previous,int capture=12)=>previous with
    {
        Version=previous.Version+1,PublishedUtc=At.AddMinutes(3),CapturedUtc=At.AddMinutes(capture),
        PayloadSha256=D('C'),PreviousRevisionSha256=CreateRevisionHash(previous)
    };
    public void Dispose()=>Directory.Delete(directory,recursive:true);
    private static byte[] Encode(Archive.ArchivedSnapshot archive)
    {
        using var output=new MemoryStream();
        Archive.Write(output,archive);
        return output.ToArray();
    }

    [Fact]
    public void File_round_trip_replays_exact_historical_contract_and_eligible_lineage()
    {
        var c=Contract();var rows=Rows(c);
        var correction=Correction(rows[0],5);
        var expected=Build(c,[..rows,correction],At.AddMinutes(10));
        var archive=Archive.Create(c,[..rows,correction],At.AddMinutes(10));
        var file=Path.Combine(directory,"snapshot.json");
        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write))
            Archive.Write(output,archive);
        var original=File.ReadAllBytes(file);
        using(var input=File.OpenRead(file))
        {
            var restored=Archive.Read(input,expected.SnapshotSha256);
            Assert.Equal(expected.ContractSha256,restored.View.ContractSha256);
            Assert.Equal(expected.SnapshotSha256,restored.View.SnapshotSha256);
            Assert.Equal("demo-schema-v1",restored.Contract.SchemaId);
            Assert.Equal("demo-source",restored.Contract.SourceId);
            Assert.Equal(3,restored.EligibleRevisions.Count);
            Assert.Equal(expected.Rows,restored.View.Rows);
            Assert.False(restored.View.HistoricalCompletenessVerified);
            Assert.False(restored.View.SourceAuthenticityVerified);
            Assert.False(restored.View.ExecutionAuthorized);
            Assert.False(restored.View.TradingAuthorized);
        }
        Assert.Equal(original,File.ReadAllBytes(file));
    }

    [Fact]
    public void Future_correction_does_not_change_earlier_archive_bytes_or_lineage()
    {
        var c=Contract();var rows=Rows(c);
        var before=Archive.Create(c,rows,At.AddMinutes(10));
        var after=Archive.Create(c,[..rows,Correction(rows[0])],At.AddMinutes(10));
        Assert.Equal(before.View.SnapshotSha256,after.View.SnapshotSha256);
        Assert.Equal(Encode(before),Encode(after));
        Assert.Equal(2,after.EligibleRevisions.Count);
        var later=Archive.Create(c,[..rows,Correction(rows[0])],At.AddMinutes(12));
        Assert.Equal(3,later.EligibleRevisions.Count);
        Assert.NotEqual(before.View.SnapshotSha256,later.View.SnapshotSha256);
        Assert.Equal(2,later.View.Rows.Single(x=>x.Key=="demo-a").Version);
    }

    [Fact]
    public void Order_and_equivalent_UTC_offsets_preserve_canonical_bytes()
    {
        var c=Contract();var rows=Rows(c);
        var offset=TimeSpan.FromHours(-4);
        var copy=rows.Reverse().Select(x=>x with
        {
            EffectiveUtc=x.EffectiveUtc.ToOffset(offset),PublishedUtc=x.PublishedUtc.ToOffset(offset),
            CapturedUtc=x.CapturedUtc.ToOffset(offset)
        }).ToArray();
        var a=Archive.Create(c,rows,At.AddMinutes(10));
        var b=Archive.Create(c with{RequiredKeys=c.RequiredKeys.Reverse().ToArray()},
            copy,At.AddMinutes(10).ToOffset(offset));
        Assert.Equal(Encode(a),Encode(b));
    }

    [Fact]
    public void Expected_identity_and_complete_canonical_document_are_required()
    {
        var c=Contract();var archived=Archive.Create(c,Rows(c),At.AddMinutes(10));
        var bytes=Encode(archived);var identity=archived.View.SnapshotSha256;
        using var incorrect=new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(()=>Archive.Read(incorrect,D('F')));
        using var truncated=new MemoryStream(bytes[..^1]);
        Assert.Throws<InvalidDataException>(()=>Archive.Read(truncated,identity));
        using var nonCanonical=new MemoryStream([..bytes,(byte)' ']);
        Assert.Throws<InvalidDataException>(()=>Archive.Read(nonCanonical,identity));
    }

    [Fact]
    public void Writes_require_new_empty_destination_and_preserve_existing_bytes()
    {
        var c=Contract();var archive=Archive.Create(c,Rows(c),At.AddMinutes(10));
        using var output=new MemoryStream();
        byte[] existing=[1,2,3];output.Write(existing);output.Position=0;
        Assert.Throws<ArgumentException>(()=>Archive.Write(output,archive));
        Assert.Equal(existing,output.ToArray());
    }

    [Fact]
    public void Nonfictional_contract_and_incomplete_eligible_chain_are_rejected()
    {
        var c=Contract();var rows=Rows(c);
        var real=c with{SourceId="real-source"};
        Assert.Throws<ArgumentException>(()=>Archive.Create(real,Rows(real),At.AddMinutes(10)));
        Assert.Throws<ArgumentException>(()=>Archive.Create(c,[rows[0]],At.AddMinutes(10)));
        Assert.Throws<ArgumentException>(()=>Archive.Create(c,[..rows,Correction(rows[0],5) with{Version=3}],
            At.AddMinutes(10)));
    }
}