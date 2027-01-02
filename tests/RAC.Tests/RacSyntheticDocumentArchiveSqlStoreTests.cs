using System.Text.Json;
using Microsoft.Data.SqlClient;
using RAC.Application;
using RAC.Infrastructure;
using Archive=RAC.Application.RacSyntheticDocumentRevisionArchive;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;

namespace RAC.Tests;

public sealed class RacSyntheticDocumentArchiveSqlStoreTests
{
    private static readonly Entry A=new("demo-1","demo-topic",1,"demo-a","demo-source-a",true);
    private static readonly Entry B=new("demo-2","demo-topic",1,"demo-b","demo-source-b",false);
    private static readonly Entry C=new("demo-3","demo-topic",2,"demo-c","demo-source-a",true);

    [Fact]
    public async Task Reopens_immutable_document_versions_and_consults_full_conflict()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var first=await db.Store().SaveAsync(Archive.Create([A]),default);
        var next=await db.Store().AppendAsync(first,[B,C],default);
        Assert.NotEqual(first,next);
        Assert.Single((await db.Store().LoadAsync(first,default)).Entries);
        Assert.Equal(3,(await db.Store().LoadAsync(next,default)).Entries.Count);
        var query=await db.Store().QueryAsync(next,new(Topic:"demo-topic",Version:1,SourceId:"demo-source-a"),default);
        Assert.Equal("CONFLICTING_VALUES",Assert.Single(query.Groups).Status);
        var diff=await db.Store().CompareAsync(first,next,default);
        Assert.True(diff.IsAppendOnly);
        Assert.Equal(new[]{"demo-2","demo-3"},diff.AddedIds);
        Assert.Equal(2L,await db.CountAsync());
    }
    [Fact]
    public async Task Concurrent_identical_saves_and_retries_keep_one_row()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var snapshot=Archive.Create([A,B]);
        var ids=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>db.Store().SaveAsync(snapshot,default)));
        Assert.Single(ids.Distinct());
        Assert.Equal(ids[0],await db.Store().AppendAsync(ids[0],[A,A],default));
        Assert.Equal(1L,await db.CountAsync());
    }
    [Fact]
    public async Task Different_content_for_existing_declaration_does_not_add_a_version()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var first=await db.Store().SaveAsync(Archive.Create([A]),default);
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().AppendAsync(first,[A with{Value="demo-other"}],default));
        Assert.Equal(A,Assert.Single((await db.Store().LoadAsync(first,default)).Entries));
        Assert.Equal(1L,await db.CountAsync());
    }
    [Fact]
    public async Task Accidental_incomplete_fixture_copy_is_not_reused_as_valid()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var snapshot=Archive.Create([A]);
        var id=await db.Store().SaveAsync(snapshot,default);
        await db.ReplaceFixturePayloadAsync(id);
        await Assert.ThrowsAsync<InvalidDataException>(()=>db.Store().LoadAsync(id,default));
        await Assert.ThrowsAsync<InvalidDataException>(()=>db.Store().SaveAsync(snapshot,default));
        Assert.Equal(1L,await db.CountAsync());
    }
    [Fact]
    public async Task Rejects_nonfixture_database_before_opening_and_invalid_identity()
    {
        var wrong=new RacSyntheticDocumentArchiveSqlStore(()=>new SqlConnection(new SqlConnectionStringBuilder
        {DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="master",IntegratedSecurity=true,Pooling=false}.ConnectionString));
        await Assert.ThrowsAsync<ArgumentException>(()=>wrong.SaveAsync(Archive.Create([A]),default));
        await Assert.ThrowsAsync<ArgumentException>(()=>wrong.LoadAsync("invalid",default));
    }

    [Fact]
    public async Task Local_file_snapshot_imports_into_sql_with_exact_original_identity()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var directory=Directory.CreateTempSubdirectory("rac-doc-transfer-").FullName;
        try
        {
            var local=new RacSyntheticDocumentArchiveStore(directory);
            var id=local.Save(Archive.Create([A,B,C]));
            using var source=File.OpenRead(Assert.Single(Directory.GetFiles(directory)));
            Assert.Equal(id,await db.Store().ImportAsync(id,source,default));
            Assert.True(source.CanRead);
            Assert.Equal(local.Load(id).Entries,(await db.Store().LoadAsync(id,default)).Entries);
            Assert.Equal(1L,await db.CountAsync());
        }
        finally{Directory.Delete(directory,recursive:true);}
    }
    [Fact]
    public async Task Sql_export_reopens_from_file_and_restores_into_another_disposable_database()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var original=await Fixture.CreateAsync();
        await using var restored=await Fixture.CreateAsync();
        var id=await original.Store().SaveAsync(Archive.Create([A,B,C]),default);
        var file=Path.Combine(Path.GetTempPath(),"rac-doc-transfer-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write))
                await original.Store().ExportAsync(id,output,default);
            using(var input=File.OpenRead(file))
                Assert.Equal(id,await restored.Store().ImportAsync(id,input,default));
            var recovered=await restored.Store().QueryAsync(id,new(ConflictsOnly:true),default);
            Assert.Equal(id,recovered.SnapshotEvidenceSha256);
            Assert.Equal("CONFLICTING_VALUES",Assert.Single(recovered.Groups).Status);
            Assert.Equal(1L,await restored.CountAsync());
        }
        finally{File.Delete(file);}
    }
    [Fact]
    public async Task Import_requires_expected_identity_and_malformed_snapshot_never_inserts()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var snapshot=Archive.Create([A]);
        using var valid=new MemoryStream();Archive.Write(valid,snapshot);valid.Position=0;
        await Assert.ThrowsAsync<InvalidDataException>(()=>db.Store().ImportAsync(new string('A',64),valid,default));
        using var incomplete=new MemoryStream(valid.ToArray()[..^1]);
        await Assert.ThrowsAsync<InvalidDataException>(()=>db.Store().ImportAsync(snapshot.Review.EvidenceSha256,incomplete,default));
        Assert.True(valid.CanRead);Assert.Equal(0L,await db.CountAsync());
    }
    [Fact]
    public async Task Export_requires_new_empty_stream_and_preserves_existing_bytes()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var id=await db.Store().SaveAsync(Archive.Create([A]),default);
        using var existing=new MemoryStream();existing.WriteByte(42);existing.Position=0;
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().ExportAsync(id,existing,default));
        Assert.Equal(new byte[]{42},existing.ToArray());
        using var fresh=new MemoryStream();
        await db.Store().ExportAsync(id,fresh,default);
        Assert.True(fresh.CanWrite);
        fresh.Position=0;Assert.Equal(id,Archive.Read(fresh).Review.EvidenceSha256);
    }
    [Fact]
    public async Task Repeated_import_of_same_canonical_bytes_is_idempotent()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var snapshot=Archive.Create([A,B]);
        using var bytes=new MemoryStream();Archive.Write(bytes,snapshot);
        var id=snapshot.Review.EvidenceSha256;
        for(var n=0;n<2;n++)
        {
            bytes.Position=0;
            Assert.Equal(id,await db.Store().ImportAsync(id,bytes,default));
        }
        Assert.Equal(1L,await db.CountAsync());
        using var exported=new MemoryStream();await db.Store().ExportAsync(id,exported,default);
        Assert.Equal(bytes.ToArray(),exported.ToArray());
    }

    private static readonly DateTimeOffset PresentationAt=new(2026,1,31,12,0,0,TimeSpan.Zero);

    [Fact]
    public async Task Sql_projection_matches_local_file_and_preserves_competing_values()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var directory=Directory.CreateTempSubdirectory("rac-doc-sql-graph-").FullName;
        try
        {
            var file=new RacSyntheticDocumentArchiveStore(directory);
            var id=file.Save(Archive.Create([A,B,C]));
            await db.Store().SaveAsync(Archive.Create([A,B,C]),default);
            var filter=new RacSyntheticDocumentArchiveQuery.Filter(Version:1,SourceId:"demo-source-a");
            var direct=file.ProjectBrain(id,filter,PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt);
            var projected=await db.Store().ProjectBrainAsync(id,filter,PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default);
            Assert.Equal(id,projected.Query.SnapshotEvidenceSha256);
            Assert.Equal("CONFLICTING_VALUES",Assert.Single(projected.Query.Groups).Status);
            Assert.Equal(2,projected.Graph.Relations.Count);
            Assert.Equal(direct.Graph.SnapshotSha256,projected.Graph.SnapshotSha256);
            Assert.False(projected.Graph.AuthorizationVerified);
            Assert.False(projected.Graph.OriginContentVerified);
            Assert.False(projected.Graph.ExecutionAuthorized);
            Assert.False(projected.Graph.TradingAuthorized);
            Assert.Equal(1L,await db.CountAsync());
        }
        finally{Directory.Delete(directory,recursive:true);}
    }

    [Fact]
    public async Task Sql_projection_keeps_old_version_without_later_conflicting_declaration()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var first=await db.Store().SaveAsync(Archive.Create([A]),default);
        var second=await db.Store().AppendAsync(first,[B],default);
        var oldGraph=await db.Store().ProjectBrainAsync(first,new(),PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default);
        var newGraph=await db.Store().ProjectBrainAsync(second,new(),PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default);
        Assert.Single(oldGraph.Graph.Relations);
        Assert.Equal(2,newGraph.Graph.Relations.Count);
        Assert.NotEqual(oldGraph.Graph.SnapshotSha256,newGraph.Graph.SnapshotSha256);
        Assert.Equal(2L,await db.CountAsync());
    }

    [Fact]
    public async Task Projection_reproduces_after_export_and_restore_to_another_fixture()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var first=await Fixture.CreateAsync();
        await using var second=await Fixture.CreateAsync();
        var identity=await first.Store().SaveAsync(Archive.Create([A,B,C]),default);
        using var bytes=new MemoryStream();
        await first.Store().ExportAsync(identity,bytes,default);
        bytes.Position=0;
        await second.Store().ImportAsync(identity,bytes,default);
        var original=await first.Store().ProjectBrainAsync(identity,new(),PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default);
        var restored=await second.Store().ProjectBrainAsync(identity,new(),PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default);
        Assert.Equal(original.Graph.SnapshotSha256,restored.Graph.SnapshotSha256);
        Assert.Equal(original.GroupNodes.ToArray(),restored.GroupNodes.ToArray());
        Assert.Equal(1L,await first.CountAsync());Assert.Equal(1L,await second.CountAsync());
    }

    [Fact]
    public async Task Sql_projection_of_empty_query_does_not_insert_or_invent_nodes()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var identity=await db.Store().SaveAsync(Archive.Create([A]),default);
        var graph=await db.Store().ProjectBrainAsync(identity,new(Topic:"demo-absent"),PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default);
        Assert.Empty(graph.Graph.Nodes);Assert.Empty(graph.Graph.Relations);
        Assert.Equal("NO_SCOPED_EVIDENCE",graph.Graph.Status);Assert.Equal(1L,await db.CountAsync());
    }

    [Fact]
    public async Task Sql_projection_rejects_unavailable_identity_and_invalid_presentation_window()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var identity=await db.Store().SaveAsync(Archive.Create([A]),default);
        await Assert.ThrowsAsync<FileNotFoundException>(()=>db.Store().ProjectBrainAsync(new string('F',64),new(),PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().ProjectBrainAsync(identity,new(),PresentationAt,PresentationAt,PresentationAt,default));
        Assert.Equal(1L,await db.CountAsync());
    }

    [Fact]
    public async Task Sql_brain_export_matches_file_and_survives_disposable_restore()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var first=await Fixture.CreateAsync();
        await using var second=await Fixture.CreateAsync();
        var directory=Directory.CreateTempSubdirectory("rac-doc-sql-export-").FullName;
        try
        {
            var snapshot=Archive.Create([A,B,C]);
            var id=await first.Store().SaveAsync(snapshot,default);
            var file=new RacSyntheticDocumentArchiveStore(directory);
            Assert.Equal(id,file.Save(snapshot));
            var filter=new RacSyntheticDocumentArchiveQuery.Filter(Version:1,SourceId:"demo-source-a");
            using var local=new MemoryStream();using var sql=new MemoryStream();using var restored=new MemoryStream();
            file.ExportBrainJson(id,local,filter,PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt);
            await first.Store().ExportBrainJsonAsync(id,sql,filter,PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default);
            using var archive=new MemoryStream();await first.Store().ExportAsync(id,archive,default);
            archive.Position=0;await second.Store().ImportAsync(id,archive,default);
            await second.Store().ExportBrainJsonAsync(id,restored,filter,PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default);
            Assert.Equal(local.ToArray(),sql.ToArray());Assert.Equal(local.ToArray(),restored.ToArray());
            Assert.Equal(1L,await first.CountAsync());Assert.Equal(1L,await second.CountAsync());
        }
        finally{Directory.Delete(directory,recursive:true);}
    }

    [Fact]
    public async Task Sql_brain_export_rejects_unavailable_identity_and_cancellation_without_output()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var id=await db.Store().SaveAsync(Archive.Create([A]),default);
        using var empty=new MemoryStream();
        await Assert.ThrowsAsync<FileNotFoundException>(()=>db.Store().ExportBrainJsonAsync(new string('F',64),empty,new(),PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,default));
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>db.Store().ExportBrainJsonAsync(id,empty,new(),PresentationAt.AddMinutes(-1),PresentationAt.AddMinutes(1),PresentationAt,cancelled.Token));
        Assert.Equal(0L,empty.Length);Assert.Equal(1L,await db.CountAsync());
    }
    [Fact]
    public async Task Two_explicit_document_versions_restore_in_reverse_order_and_preserve_conflict_report()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var original=await Fixture.CreateAsync();
        await using var restored=await Fixture.CreateAsync();
        var oldId=await original.Store().SaveAsync(Archive.Create([A,C]),default);
        var changed=A with{SourceId="demo-source-other"};
        var newId=await original.Store().SaveAsync(Archive.Create([changed,B]),default);
        Assert.NotEqual(oldId,newId);

        using var oldBytes=new MemoryStream();
        using var newBytes=new MemoryStream();
        await original.Store().ExportAsync(oldId,oldBytes,default);
        await original.Store().ExportAsync(newId,newBytes,default);

        // The caller selects two immutable snapshots by identity, not insertion order.
        newBytes.Position=0;
        Assert.Equal(newId,await restored.Store().ImportAsync(newId,newBytes,default));
        oldBytes.Position=0;
        Assert.Equal(oldId,await restored.Store().ImportAsync(oldId,oldBytes,default));
        newBytes.Position=0;
        Assert.Equal(newId,await restored.Store().ImportAsync(newId,newBytes,default));

        var recoveredOld=await restored.Store().LoadAsync(oldId,default);
        var recoveredNew=await restored.Store().LoadAsync(newId,default);
        Assert.Equal(new[]{A,C},recoveredOld.Entries.ToArray());
        Assert.Equal(new[]{changed,B},recoveredNew.Entries.ToArray());

        var report=RacSyntheticDocumentArchiveQuery.DescribeComparison(recoveredOld,recoveredNew);
        Assert.Equal(oldId,report.Summary.PriorEvidenceSha256);
        Assert.Equal(newId,report.Summary.CandidateEvidenceSha256);
        Assert.Equal(new[]{"demo-2"},report.Summary.AddedIds.ToArray());
        Assert.Equal(new[]{"demo-3"},report.Summary.MissingIds.ToArray());
        Assert.Equal(new[]{"demo-1"},report.Summary.ChangedIds.ToArray());
        Assert.False(report.Summary.IsAppendOnly);
        var conflict=report.Groups.Single(x=>x.Key.Topic=="demo-topic"&&x.Key.Version==1);
        Assert.Equal("CONFLICT_INTRODUCED",conflict.Status);
        Assert.Equal(new[]{changed,B},conflict.Candidate!.Values.SelectMany(x=>x.Evidence).ToArray());
        Assert.False(report.RecordsModified);
        Assert.False(report.SelectionMade);
        Assert.False(report.IndependentValidationVerified);

        using var beforeReport=new MemoryStream();
        using var afterReport=new MemoryStream();
        using var restoredReport=new MemoryStream();
        RacSyntheticDocumentArchiveQuery.ExportComparisonJson(beforeReport,recoveredOld,recoveredNew);
        await original.Store().ExportComparisonJsonAsync(oldId,newId,afterReport,default);
        await restored.Store().ExportComparisonJsonAsync(oldId,newId,restoredReport,default);
        Assert.Equal(beforeReport.ToArray(),afterReport.ToArray());
        Assert.Equal(beforeReport.ToArray(),restoredReport.ToArray());

        // The existing file-store export uses the same explicit selection and consumer schema.
        var directory=Directory.CreateTempSubdirectory("rac-doc-sql-comparison-").FullName;
        try
        {
            var local=new RacSyntheticDocumentArchiveStore(directory);
            Assert.Equal(oldId,local.Save(recoveredOld));Assert.Equal(newId,local.Save(recoveredNew));
            using var localReport=new MemoryStream();
            local.ExportComparisonJson(oldId,newId,localReport);
            Assert.Equal(localReport.ToArray(),restoredReport.ToArray());
            Assert.Equal(2,Directory.GetFiles(directory).Length);
        }
        finally{Directory.Delete(directory,recursive:true);}

        using var reverse=new MemoryStream();
        await restored.Store().ExportComparisonJsonAsync(newId,oldId,reverse,default);
        using var reverseExpected=new MemoryStream();
        RacSyntheticDocumentArchiveQuery.ExportComparisonJson(reverseExpected,recoveredNew,recoveredOld);
        Assert.Equal(reverseExpected.ToArray(),reverse.ToArray());
        Assert.False(reverse.ToArray().SequenceEqual(restoredReport.ToArray()));

        using var oldRoundTrip=new MemoryStream();
        using var newRoundTrip=new MemoryStream();
        await restored.Store().ExportAsync(oldId,oldRoundTrip,default);
        await restored.Store().ExportAsync(newId,newRoundTrip,default);
        Assert.Equal(oldBytes.ToArray(),oldRoundTrip.ToArray());
        Assert.Equal(newBytes.ToArray(),newRoundTrip.ToArray());
        Assert.Equal(2L,await original.CountAsync());
        Assert.Equal(2L,await restored.CountAsync());
    }

    [Fact]
    public async Task Sql_comparison_export_refuses_invalid_destination_selection_and_cancel_before_connection()
    {
        var opens=0;
        var store=new RacSyntheticDocumentArchiveSqlStore(()=>{opens++;throw new InvalidOperationException("No fixture connection expected.");});
        var prior=new string('A',64);var candidate=new string('B',64);
        using var existing=new MemoryStream();existing.WriteByte(42);existing.Position=0;
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ExportComparisonJsonAsync(prior,candidate,existing,default));
        Assert.Equal(new byte[]{42},existing.ToArray());Assert.Equal(0L,existing.Position);
        using var displaced=new MemoryStream();displaced.Position=1;
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ExportComparisonJsonAsync(prior,candidate,displaced,default));
        Assert.Equal(0L,displaced.Length);Assert.Equal(1L,displaced.Position);
        using var empty=new MemoryStream();
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ExportComparisonJsonAsync("invalid",candidate,empty,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ExportComparisonJsonAsync(prior,"invalid",empty,default));
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.ExportComparisonJsonAsync(prior,candidate,empty,cancelled.Token));
        Assert.Equal(0L,empty.Length);Assert.Equal(0,opens);
    }

    [Fact]
    public async Task Sql_comparison_export_requires_both_available_canonical_snapshots_without_output_on_failure()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var store=db.Store();
        var prior=await store.SaveAsync(Archive.Create([A]),default);
        var candidate=await store.AppendAsync(prior,[B],default);
        using var empty=new MemoryStream();
        await Assert.ThrowsAsync<FileNotFoundException>(()=>store.ExportComparisonJsonAsync(prior,new string('F',64),empty,default));
        await Assert.ThrowsAsync<FileNotFoundException>(()=>store.ExportComparisonJsonAsync(new string('F',64),candidate,empty,default));
        await db.ReplaceFixturePayloadAsync(candidate);
        await Assert.ThrowsAsync<InvalidDataException>(()=>store.ExportComparisonJsonAsync(prior,candidate,empty,default));
        Assert.Equal(0L,empty.Length);
        Assert.Equal(0L,empty.Position);
        Assert.Equal(2L,await db.CountAsync());
        Assert.Equal(A,Assert.Single((await store.LoadAsync(prior,default)).Entries));
    }

    // Reuse the existing browser fixture's exact fictional declarations; no
    // projection, digest or memory eligibility is inferred by the SQL adapter.
    private static Archive.Snapshot MemoryFixture()=>Archive.Create([
        new("demo-a","demo-topic",1,"demo-value-a","demo-source-a",true),
        new("demo-b","demo-topic",1,"demo-value-b","demo-source-b",true),
        new("demo-c","demo-topic",2,"demo-value-c","demo-source-a",true),
        new("demo-d","demo-topic",2,"demo-value-c","demo-source-b",false)]);
    private static readonly DateTimeOffset MemoryAt=new(2026,1,31,12,0,0,TimeSpan.Zero);
    private static byte[] ArchiveBytes(Archive.Snapshot snapshot)
    {
        using var stream=new MemoryStream();Archive.Write(stream,snapshot);return stream.ToArray();
    }
    private static byte[] MemoryBrowserFixture()
    {
        for(DirectoryInfo? d=new(AppContext.BaseDirectory);d is not null;d=d.Parent)
        {
            var path=Path.Combine(d.FullName,"docs","fixtures","brain-memory-review-v1.json");
            if(File.Exists(path))return File.ReadAllBytes(path);
        }
        throw new FileNotFoundException("Fictional memory browser fixture unavailable.");
    }
    private static void AssertNoMemoryAuthority(JsonElement report)
    {
        foreach(var flag in new[]{"OriginVerified","AuthorizationVerified","PromotionAuthorized",
            "ExecutionAuthorized","TradingAuthorized"})
            Assert.False(report.GetProperty(flag).GetBoolean());
    }

    [Fact]
    public async Task Memory_export_from_independent_sql_restore_reuses_exact_existing_browser_fixture()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var original=await Fixture.CreateAsync();
        await using var restored=await Fixture.CreateAsync();
        var snapshot=MemoryFixture();
        var id=await original.Store().SaveAsync(snapshot,default);
        using var archive=new MemoryStream();
        await original.Store().ExportAsync(id,archive,default);
        var before=archive.ToArray();
        archive.Position=0;
        Assert.Equal(id,await restored.Store().ImportAsync(id,archive,default));
        var filter=new RacSyntheticDocumentArchiveQuery.Filter(SourceId:"demo-source-a");
        using var output=new MemoryStream();
        await restored.Store().ExportMemoryJsonAsync(id,output,filter,MemoryAt.AddMinutes(-1),MemoryAt.AddMinutes(1),MemoryAt,default);
        using var expected=new MemoryStream();
        RacSyntheticArchiveMemoryConsolidation.ExportJson(expected,snapshot,filter,MemoryAt.AddMinutes(-1),MemoryAt.AddMinutes(1),MemoryAt);
        Assert.Equal(expected.ToArray(),output.ToArray());
        Assert.Equal(MemoryBrowserFixture(),output.ToArray());
        using var json=JsonDocument.Parse(output.ToArray());
        var root=json.RootElement;var report=root.GetProperty("Report");
        Assert.Equal(id,root.GetProperty("ArchiveEvidenceSha256").GetString());
        Assert.Equal("PARTIAL_QUARANTINED",report.GetProperty("Status").GetString());
        Assert.Equal("CONTRADICTORY_CLAIM",Assert.Single(report.GetProperty("Reasons").EnumerateArray()).GetString());
        var claim=Assert.Single(report.GetProperty("Claims").EnumerateArray());
        Assert.Equal(0,claim.GetProperty("EvidenceDigests").GetArrayLength());
        Assert.Equal(id,Assert.Single(claim.GetProperty("HypothesisDigests").EnumerateArray()).GetString());
        AssertNoMemoryAuthority(report);
        using var emptySelection=new MemoryStream();
        await restored.Store().ExportMemoryJsonAsync(id,emptySelection,new(Topic:"demo-absent"),
            MemoryAt.AddMinutes(-1),MemoryAt.AddMinutes(1),MemoryAt,default);
        using var none=JsonDocument.Parse(emptySelection.ToArray());
        var noReport=none.RootElement.GetProperty("Report");
        Assert.Equal("NO_CURRENT_METADATA",noReport.GetProperty("Status").GetString());
        Assert.Empty(noReport.GetProperty("Claims").EnumerateArray());
        AssertNoMemoryAuthority(noReport);
        Assert.Equal(before,ArchiveBytes(await original.Store().LoadAsync(id,default)));
        Assert.Equal(before,ArchiveBytes(await restored.Store().LoadAsync(id,default)));
        Assert.Equal(1L,await original.CountAsync());
        Assert.Equal(1L,await restored.CountAsync());
    }

    [Fact]
    public async Task Memory_export_missing_or_invalid_window_leaves_empty_destination_and_snapshot_unchanged()
    {
        if(!OperatingSystem.IsWindows())return;
        await using var db=await Fixture.CreateAsync();
        var snapshot=MemoryFixture();var id=await db.Store().SaveAsync(snapshot,default);
        using var output=new MemoryStream();
        await Assert.ThrowsAsync<FileNotFoundException>(()=>db.Store().ExportMemoryJsonAsync(new string('F',64),output,new(),
            MemoryAt.AddMinutes(-1),MemoryAt.AddMinutes(1),MemoryAt,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().ExportMemoryJsonAsync(id,output,new(),MemoryAt,MemoryAt,MemoryAt,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>db.Store().ExportMemoryJsonAsync(id,output,new(Version:0),
            MemoryAt.AddMinutes(-1),MemoryAt.AddMinutes(1),MemoryAt,default));
        Assert.Equal(0L,output.Length);Assert.Equal(0L,output.Position);
        Assert.Equal(1L,await db.CountAsync());
        Assert.Equal(ArchiveBytes(snapshot),ArchiveBytes(await db.Store().LoadAsync(id,default)));
    }

    [Fact]
    public async Task Memory_export_rejects_displaced_nonempty_invalid_identity_and_cancelled_before_fixture_read()
    {
        int opens=0;
        var store=new RacSyntheticDocumentArchiveSqlStore(()=>{opens++;throw new InvalidOperationException("Unexpected fixture connection.");});
        var id=MemoryFixture().Review.EvidenceSha256;
        using var existing=new MemoryStream();existing.WriteByte(42);existing.Position=0;
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ExportMemoryJsonAsync(id,existing,new(),MemoryAt.AddMinutes(-1),MemoryAt.AddMinutes(1),MemoryAt,default));
        Assert.Equal(new byte[]{42},existing.ToArray());Assert.Equal(0L,existing.Position);
        using var shifted=new MemoryStream();shifted.Position=1;
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ExportMemoryJsonAsync(id,shifted,new(),MemoryAt.AddMinutes(-1),MemoryAt.AddMinutes(1),MemoryAt,default));
        Assert.Equal(0L,shifted.Length);Assert.Equal(1L,shifted.Position);
        using var empty=new MemoryStream();
        await Assert.ThrowsAsync<ArgumentException>(()=>store.ExportMemoryJsonAsync("invalid",empty,new(),MemoryAt.AddMinutes(-1),MemoryAt.AddMinutes(1),MemoryAt,default));
        using var ct=new CancellationTokenSource();ct.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.ExportMemoryJsonAsync(id,empty,new(),MemoryAt.AddMinutes(-1),MemoryAt.AddMinutes(1),MemoryAt,ct.Token));
        Assert.Equal(0,opens);Assert.Equal(0L,empty.Position);Assert.Equal(0L,empty.Length);
    }

    private sealed class Fixture:IAsyncDisposable
    {
        private readonly string name="RAC_DOCUMENT_ARCHIVE_TEST_"+Guid.NewGuid().ToString("N");
        private SqlConnection Connect(string catalog)=>new(new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=catalog,IntegratedSecurity=true,
            TrustServerCertificate=true,Pooling=false,ConnectTimeout=20
        }.ConnectionString);
        public RacSyntheticDocumentArchiveSqlStore Store()=>new(()=>Connect(name));
        public static async Task<Fixture> CreateAsync()
        {
            var f=new Fixture();
            try
            {
                await using(var master=f.Connect("master"))
                {
                    await master.OpenAsync();
                    await using var cmd=master.CreateCommand();cmd.CommandText=$"CREATE DATABASE [{f.name}]";
                    await cmd.ExecuteNonQueryAsync();
                }
                string? ddl=null;
                for(var d=new DirectoryInfo(AppContext.BaseDirectory);d is not null;d=d.Parent)
                {
                    var path=Path.Combine(d.FullName,"docs","sql","stage20-document-archive-fixture-v1.sql");
                    if(File.Exists(path)){ddl=await File.ReadAllTextAsync(path);break;}
                }
                if(ddl is null)throw new FileNotFoundException("Fictional document archive DDL unavailable.");
                await using var connection=f.Connect(f.name);await connection.OpenAsync();
                await using var command=connection.CreateCommand();command.CommandText=ddl;
                await command.ExecuteNonQueryAsync();
                return f;
            }
            catch{await f.DisposeAsync();throw;}
        }
        public async Task<long> CountAsync()
        {
            await using var connection=Connect(name);await connection.OpenAsync();
            await using var command=connection.CreateCommand();command.CommandText="SELECT COUNT_BIG(*) FROM dbo.SyntheticDocumentArchive";
            return (long)(await command.ExecuteScalarAsync())!;
        }
        public async Task ReplaceFixturePayloadAsync(string id)
        {
            await using var connection=Connect(name);await connection.OpenAsync();
            await using var command=connection.CreateCommand();
            command.CommandText="UPDATE dbo.SyntheticDocumentArchive SET Payload=@payload WHERE SnapshotSha256=@digest";
            command.Parameters.Add("@payload",System.Data.SqlDbType.VarBinary,-1).Value=new byte[]{1,2,3};
            command.Parameters.Add("@digest",System.Data.SqlDbType.Char,64).Value=id;
            await command.ExecuteNonQueryAsync();
        }
        public async ValueTask DisposeAsync()
        {
            await using var connection=Connect("master");await connection.OpenAsync();
            await using var command=connection.CreateCommand();
            command.CommandText=$"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END";
            await command.ExecuteNonQueryAsync();
        }
    }
}
