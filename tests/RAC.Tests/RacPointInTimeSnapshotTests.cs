using RAC.Application;
using static RAC.Application.RacPointInTimeSnapshot;

namespace RAC.Tests;

public sealed class RacPointInTimeSnapshotTests
{
    private static readonly DateTimeOffset Start=DateTimeOffset.Parse("2026-12-22T10:00:00Z");
    private static string D(char c)=>new(c,64);
    private static DataContract Contract()=>new("synthetic-dataset","schema-v1","local-source",["fact-a","fact-b"]);
    private static Revision[] BaseRows(DataContract c)=>
        [new(CreateContractHash(c),"fact-a",1,Start,Start.AddMinutes(1),Start.AddMinutes(2),D('A'),null),
         new(CreateContractHash(c),"fact-b",1,Start,Start.AddMinutes(1),Start.AddMinutes(2),D('B'),null)];
    private static Revision Correction(Revision previous,int captureMinute=12)=>previous with
    {
        Version=previous.Version+1,PublishedUtc=Start.AddMinutes(3),CapturedUtc=Start.AddMinutes(captureMinute),
        PayloadSha256=D('C'),PreviousRevisionSha256=CreateRevisionHash(previous)
    };
    private static Snapshot Replay(DataContract c,IReadOnlyList<Revision> rows,int minute=10)=>
        Build(c,rows,Start.AddMinutes(minute));

    [Fact]
    public void Correction_with_late_capture_cannot_change_previous_snapshot()
    {
        var c=Contract();var rows=BaseRows(c);var before=Replay(c,rows);
        var correction=Correction(rows[0]);
        var replayed=Replay(c,[..rows,correction]);
        Assert.Equal(before.SnapshotSha256,replayed.SnapshotSha256);
        Assert.Equal(2,replayed.EligibleRevisionCount);
        Assert.Equal(D('A'),replayed.Rows.Single(x=>x.Key=="fact-a").PayloadSha256);
        var later=Replay(c,[..rows,correction],12);
        Assert.Equal(3,later.EligibleRevisionCount);
        Assert.Equal(2,later.Rows.Single(x=>x.Key=="fact-a").Version);
        Assert.Equal(D('C'),later.Rows.Single(x=>x.Key=="fact-a").PayloadSha256);
        Assert.NotEqual(before.SnapshotSha256,later.SnapshotSha256);
        Assert.False(later.SourceAuthenticityVerified);
        Assert.False(later.HistoricalCompletenessVerified);
        Assert.False(later.ExecutionAuthorized);
        Assert.False(later.TradingAuthorized);
    }

    [Fact]
    public void Capture_at_cutoff_is_included_and_UTC_equivalent_times_hash_identically()
    {
        var c=Contract();var rows=BaseRows(c);
        var a=Replay(c,[..rows,Correction(rows[0],10)]);
        Assert.Equal(2,a.Rows.Single(x=>x.Key=="fact-a").Version);
        var offsets=rows.Select(x=>x with{EffectiveUtc=x.EffectiveUtc.ToOffset(TimeSpan.FromHours(-4)),
            PublishedUtc=x.PublishedUtc.ToOffset(TimeSpan.FromHours(-4)),CapturedUtc=x.CapturedUtc.ToOffset(TimeSpan.FromHours(-4))}).ToArray();
        Assert.Equal(Replay(c,rows).SnapshotSha256,
            Build(c,offsets,Start.AddMinutes(10).ToOffset(TimeSpan.FromHours(-4))).SnapshotSha256);
    }

    [Fact]
    public void Missing_key_revision_gap_duplicate_and_unknown_key_are_rejected()
    {
        var c=Contract();var rows=BaseRows(c);
        Assert.Throws<ArgumentException>(()=>Replay(c,[rows[0]]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[..rows,rows[0]]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[..rows,Correction(rows[0],5) with{Version=3}]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[..rows,rows[0] with{Key="unknown"}]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[Correction(rows[0],5),rows[1]]));
    }

    [Fact]
    public void Revision_chain_binds_predecessor_and_effective_identity()
    {
        var c=Contract();var rows=BaseRows(c);var revised=Correction(rows[0],5);
        Assert.Throws<ArgumentException>(()=>Replay(c,[..rows,revised with{PreviousRevisionSha256=D('D')}]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[..rows,revised with{EffectiveUtc=Start.AddMinutes(1)}]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[..rows,revised with{CapturedUtc=rows[0].CapturedUtc}]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[..rows,revised with{PublishedUtc=Start}]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[rows[0] with{PreviousRevisionSha256=D('D')},rows[1]]));
    }

    [Fact]
    public void Publication_and_capture_must_follow_effective_time_without_lookahead()
    {
        var c=Contract();var rows=BaseRows(c);
        Assert.Throws<ArgumentException>(()=>Replay(c,[rows[0] with{PublishedUtc=Start.AddMinutes(-1)},rows[1]]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[rows[0] with{CapturedUtc=Start},rows[1]]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[rows[0] with{PublishedUtc=Start.AddMinutes(12)},rows[1]]));
    }

    [Fact]
    public void Contract_binds_schema_source_and_keys_no_silent_coercion()
    {
        var c=Contract();var hash=CreateContractHash(c);var rows=BaseRows(c);
        Assert.Equal(hash,CreateContractHash(c with{RequiredKeys=c.RequiredKeys.Reverse().ToArray()}));
        Assert.NotEqual(hash,CreateContractHash(c with{SchemaId="schema-v2"}));
        Assert.NotEqual(hash,CreateContractHash(c with{SourceId="other-source"}));
        Assert.NotEqual(hash,CreateContractHash(c with{RequiredKeys=["fact-a","fact-c"]}));
        Assert.Throws<ArgumentException>(()=>Replay(c with{SchemaId="schema-v2"},rows));
        Assert.Throws<ArgumentException>(()=>CreateContractHash(c with{RequiredKeys=["fact-a","fact-a"]}));
    }

    [Fact]
    public void Canonical_snapshot_hash_binds_all_eligible_lineage_not_just_latest_payload()
    {
        var c=Contract();var rows=BaseRows(c);var revised=Correction(rows[0],5);
        var a=Replay(c,[..rows,revised]);
        Assert.Equal(a.SnapshotSha256,Replay(c,[revised,rows[1],rows[0]]).SnapshotSha256);
        var altered=rows[0] with{PayloadSha256=D('D')};
        var b=Replay(c,[altered,rows[1],Correction(altered,5)]);
        Assert.Equal(D('C'),b.Rows.Single(x=>x.Key=="fact-a").PayloadSha256);
        Assert.NotEqual(a.SnapshotSha256,b.SnapshotSha256);
    }

    [Fact]
    public void Payload_digest_is_strict_and_future_initial_fact_does_not_fill_coverage()
    {
        var c=Contract();var rows=BaseRows(c);
        Assert.Throws<ArgumentException>(()=>Replay(c,[rows[0] with{PayloadSha256="invalid"},rows[1]]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[rows[0],rows[1] with{CapturedUtc=Start.AddMinutes(11)}]));
        Assert.Throws<ArgumentException>(()=>Replay(c,[rows[0] with{ContractSha256=D('F')},rows[1]]));
    }
}