using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RAC.Application;
using Review = RAC.Application.RacSyntheticPortfolioCashReview;
using Snapshot = RAC.Application.RacSyntheticPortfolioCashSnapshot;

namespace RAC.Tests;

public sealed class RacSyntheticPortfolioCashSnapshotTests
{
    private static readonly DateOnly Start=new(2026,1,1),End=new(2026,2,1);
    private static readonly DateTimeOffset At=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static readonly Review.ExpectedAccount A=new("SYNTH_A","SYNTH_BROKER1","SYNTH_ACCOUNT1","BRL");
    private static readonly Review.ExpectedAccount B=new("SYNTH_A","SYNTH_BROKER2","SYNTH_ACCOUNT2","BRL");
    private static readonly Review.ExpectedAccount C=new("SYNTH_B","SYNTH_BROKER1","SYNTH_ACCOUNT3","USD");
    private static RacSyntheticPortfolioRegistry Registry()
    {
        var r=new RacSyntheticPortfolioRegistry();
        r.Create("SYNTH_A","A",At);r.Create("SYNTH_B","B",At);
        r.Edit("SYNTH_A",1,"A revised",At.AddDays(1));
        return r;
    }
    private static string Fixture(Review.ExpectedAccount a,int closing=1300)=>
        $"source,account,currency,start,end,opening,closing,count\n{a.InstitutionId},{a.AccountId},{a.Currency},2026-01-01,2026-02-01,1000,{closing},2\nline,booked,kind,amount\nSYNTH_1,2026-01-05,Contribution,500\nSYNTH_2,2026-01-08,Expense,200";
    private static byte[] Bytes(Snapshot s){using var stream=new MemoryStream();s.Save(stream);return stream.ToArray();}
    private static Snapshot Restore(byte[] bytes){using var stream=new MemoryStream(bytes,false);return Snapshot.Load(stream);}
    private static Snapshot Complete()=>Snapshot.Create(Registry(),Start,End,[A,B,C],[Fixture(A),Fixture(B),Fixture(C)]);

    [Fact]
    public void File_roundtrip_replays_associations_history_and_currency_totals()
    {
        var original=Complete();
        var file=Path.Combine(Path.GetTempPath(),"rac-synthetic-cash-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)) original.Save(stream);
            Snapshot recovered;
            using(var stream=File.OpenRead(file))recovered=Snapshot.Load(stream);
            Assert.Equal(original.SnapshotSha256,recovered.SnapshotSha256);
            Assert.Equal(original.Report.EvidenceSha256,recovered.Report.EvidenceSha256);
            Assert.Equal(Bytes(original),Bytes(recovered));
            Assert.True(recovered.Report.Complete);
            Assert.Equal(new[]{A,B,C},recovered.Report.Accounts.Select(x=>x.Scope));
            Assert.Equal(2,recovered.Report.Portfolios.Single(x=>x.PortfolioId=="SYNTH_A").PortfolioVersion);
            Assert.Equal(2600L,recovered.Report.Portfolios.Single(x=>x.Currency=="BRL").ClosingMinorUnits);
            Assert.Equal(1300L,recovered.Report.Portfolios.Single(x=>x.Currency=="USD").ClosingMinorUnits);
            Assert.False(recovered.Report.TradingAuthorized);
            Assert.False(recovered.Report.TransferAuthorized);
            Assert.False(recovered.Report.CustodyVerified);
        }
        finally{File.Delete(file);}
    }

    [Fact]
    public void Same_inputs_in_different_order_have_identical_snapshot()
    {
        var first=Complete();
        var second=Snapshot.Create(Registry(),Start,End,[C,B,A],[Fixture(C),Fixture(B),Fixture(A)]);
        Assert.Equal(first.SnapshotSha256,second.SnapshotSha256);
        Assert.Equal(Bytes(first),Bytes(second));
    }

    [Fact]
    public void Snapshot_is_bound_to_registry_history_not_later_mutations()
    {
        var registry=Registry();
        var first=Snapshot.Create(registry,Start,End,[A,B,C],[Fixture(A),Fixture(B),Fixture(C)]);
        registry.Edit("SYNTH_A",2,"A new name",At.AddDays(2));
        var second=Snapshot.Create(registry,Start,End,[A,B,C],[Fixture(A),Fixture(B),Fixture(C)]);
        Assert.NotEqual(first.SnapshotSha256,second.SnapshotSha256);
        Assert.Equal("A revised",Restore(Bytes(first)).Report.Portfolios.Single(x=>x.Currency=="BRL").PortfolioName);
        Assert.Equal("A new name",Restore(Bytes(second)).Report.Portfolios.Single(x=>x.Currency=="BRL").PortfolioName);
    }

    [Fact]
    public void Incomplete_snapshot_preserves_missing_and_discrepant_accounts_without_zero()
    {
        var restored=Restore(Bytes(Snapshot.Create(Registry(),Start,End,[A,B,C],[Fixture(A,1400),Fixture(C)])));
        Assert.False(restored.Report.Complete);
        Assert.Equal("RECONCILIATION_REQUIRED",restored.Report.Accounts.Single(x=>x.Scope==A).Status);
        Assert.Equal("MISSING",restored.Report.Accounts.Single(x=>x.Scope==B).Status);
        Assert.Null(restored.Report.Portfolios.Single(x=>x.Currency=="BRL").ClosingMinorUnits);
        Assert.Equal(1300L,restored.Report.Portfolios.Single(x=>x.Currency=="USD").ClosingMinorUnits);
    }

    [Fact]
    public void Rejects_hash_mismatch_unknown_fields_and_truncation()
    {
        var bytes=Bytes(Complete());
        var text=Encoding.UTF8.GetString(bytes);
        Assert.Throws<InvalidDataException>(()=>Restore(Encoding.UTF8.GetBytes(text.Replace("SYNTH_BROKER1","SYNTH_BROKER9"))));
        Assert.Throws<InvalidDataException>(()=>Restore(Encoding.UTF8.GetBytes(text.Insert(1,"\"Unexpected\":true,"))));
        Assert.Throws<InvalidDataException>(()=>Restore(bytes[..^1]));
        Assert.Throws<InvalidDataException>(()=>Restore(Encoding.UTF8.GetBytes(" "+text)));
    }

    [Fact]
    public void Rehashed_but_inconsistent_account_or_review_digest_is_rejected()
    {
        foreach(var mode in new[]{"account","review"})
        {
            var node=JsonNode.Parse(Bytes(Complete()))!;
            var content=node["Content"]!;
            if(mode=="account")content["Accounts"]![0]!["AccountId"]="SYNTH_OTHER";
            else content["ReviewSha256"]=new string('0',64);
            node["SnapshotSha256"]=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(content)));
            Assert.Throws<InvalidDataException>(()=>Restore(JsonSerializer.SerializeToUtf8Bytes(node)));
        }
    }

    [Fact]
    public void Rejects_duplicate_outside_scope_real_labels_and_oversized_fixtures()
    {
        Assert.Throws<ArgumentException>(()=>Snapshot.Create(Registry(),Start,End,[A,B,C,A],[]));
        Assert.Throws<ArgumentException>(()=>Snapshot.Create(Registry(),Start,End,[A,B,C],[Fixture(A),Fixture(A)]));
        Assert.Throws<ArgumentException>(()=>Snapshot.Create(Registry(),Start,End,[A,B,C],[Fixture(A with{InstitutionId="REAL_BROKER"})]));
        Assert.Throws<ArgumentException>(()=>Snapshot.Create(Registry(),Start,End,[A,B,C],[new string('X',1_000_001)]));
        Assert.Throws<InvalidDataException>(()=>Restore(new byte[8*1024*1024+1]));
    }

    [Fact]
    public void Never_overwrites_existing_stream_or_accepts_nonzero_position()
    {
        var snapshot=Complete();
        using var destination=new MemoryStream();
        destination.WriteByte(42);destination.Position=0;
        Assert.Throws<ArgumentException>(()=>snapshot.Save(destination));
        Assert.Equal(new byte[]{42},destination.ToArray());
        using var source=new MemoryStream(Bytes(snapshot));source.Position=1;
        Assert.Throws<InvalidDataException>(()=>Snapshot.Load(source));
    }
}
