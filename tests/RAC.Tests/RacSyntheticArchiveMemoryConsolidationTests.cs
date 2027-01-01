using System.Security.Cryptography;
using System.Text;
using RAC.Application;
using RAC.Infrastructure;
using Archive = RAC.Application.RacSyntheticDocumentRevisionArchive;
using Query = RAC.Application.RacSyntheticDocumentArchiveQuery;
using Entry = RAC.Application.RacSyntheticDocumentRevisionReview.Entry;

namespace RAC.Tests;

public sealed class RacSyntheticArchiveMemoryConsolidationTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-doc-memory-bridge-").FullName;
    private static readonly DateTimeOffset At=new(2026,1,31,12,0,0,TimeSpan.Zero);
    private static readonly Entry A=new("demo-a","demo-topic",1,"demo-value-a","demo-source-a",true);
    private static readonly Entry B=new("demo-b","demo-topic",1,"demo-value-b","demo-source-b",true);
    private static readonly Entry C=new("demo-c","demo-topic",2,"demo-value-c","demo-source-a",true);
    private static readonly Entry D=new("demo-d","demo-topic",2,"demo-value-c","demo-source-b",false);
    public void Dispose()=>Directory.Delete(directory,recursive:true);

    private static RacCognitiveMemorySnapshot View(RacSyntheticDocumentArchiveStore store,string digest,Query.Filter filter)=>
        store.ConsolidateMemory(digest,filter,At.AddMinutes(-1),At.AddMinutes(1),At);

    private static string Hash(string text)=>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void Passive(RacCognitiveMemorySnapshot report)
    {
        Assert.False(report.OriginVerified);
        Assert.False(report.AuthorizationVerified);
        Assert.False(report.PromotionAuthorized);
        Assert.False(report.ExecutionAuthorized);
        Assert.False(report.TradingAuthorized);
    }

    [Fact]
    public void A_source_filter_keeps_the_conflicting_group_and_quarantines_without_choosing_a_value()
    {
        var store=new RacSyntheticDocumentArchiveStore(directory);
        var id=store.Save(Archive.Create([A,B,C,D]));
        var file=Assert.Single(Directory.GetFiles(directory));
        var before=File.ReadAllBytes(file);
        var result=View(store,id,new(SourceId:"demo-source-a"));

        Assert.Equal("PARTIAL_QUARANTINED",result.Status);
        Assert.Equal(new[]{"CONTRADICTORY_CLAIM"},result.Reasons);
        var claim=Assert.Single(result.Claims);
        Assert.Equal("SEMANTIC",claim.Kind);
        Assert.Equal(Hash("RAC_ARCHIVE_MEMORY_SUBJECT_V1:demo-topic"),claim.SubjectSha256);
        Assert.Equal(Hash("RAC_ARCHIVE_MEMORY_VERSION_V1:2"),claim.PredicateSha256);
        Assert.Equal(Hash("RAC_ARCHIVE_MEMORY_VALUE_V1:demo-value-c"),claim.ValueSha256);
        Assert.Empty(claim.EvidenceDigests);
        Assert.Equal(new[]{id},claim.HypothesisDigests);
        Assert.Equal(1,claim.DistinctOriginCount);
        Assert.Equal(before,File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(directory));
        Passive(result);
    }

    [Fact]
    public void Reordered_snapshots_and_multiple_declarations_of_one_value_preserve_declared_single_origin()
    {
        var store=new RacSyntheticDocumentArchiveStore(directory);
        var id=store.Save(Archive.Create([A,C,D]));
        var reordered=store.Save(Archive.Create([D,C,A]));
        Assert.Equal(id,reordered);
        var first=View(store,id,new());
        var second=View(store,reordered,new());

        Assert.Equal("CONSOLIDATED_METADATA_ONLY",first.Status);
        Assert.Empty(first.Reasons);
        Assert.Equal(2,first.Claims.Count);
        Assert.Equal(2,first.Claims.Select(x=>x.PredicateSha256).Distinct().Count());
        Assert.All(first.Claims,claim=>
        {
            Assert.Empty(claim.EvidenceDigests);
            Assert.Equal(new[]{id},claim.HypothesisDigests);
            Assert.Equal(1,claim.DistinctOriginCount);
        });
        Assert.Equal(first.SnapshotSha256,second.SnapshotSha256);
        Passive(first);
        Passive(second);
    }

    [Fact]
    public void Empty_query_and_invalid_presentation_window_do_not_supply_hypotheses()
    {
        var store=new RacSyntheticDocumentArchiveStore(directory);
        var id=store.Save(Archive.Create([A]));
        var empty=View(store,id,new(Topic:"demo-absent"));
        Assert.Equal("NO_CURRENT_METADATA",empty.Status);
        Assert.Empty(empty.Claims);
        Assert.Empty(empty.Reasons);
        Passive(empty);
        Assert.Throws<ArgumentException>(()=>store.ConsolidateMemory(id,new(),At,At,At));
        Assert.Throws<ArgumentException>(()=>store.ConsolidateMemory(id,new(Topic:"demo-absent"),At.AddMinutes(-1),At,At));
        Assert.Single(Directory.GetFiles(directory));
    }
}
