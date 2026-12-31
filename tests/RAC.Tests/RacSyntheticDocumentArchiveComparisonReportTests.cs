using System.Text.Json;
using RAC.Application;
using RAC.Infrastructure;
using Query=RAC.Application.RacSyntheticDocumentArchiveQuery;
using Archive=RAC.Application.RacSyntheticDocumentRevisionArchive;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;

namespace RAC.Tests;

public sealed class RacSyntheticDocumentArchiveComparisonReportTests : IDisposable
{
    private readonly string root=Directory.CreateTempSubdirectory("rac-document-diff-").FullName;
    private static readonly Entry A=new("demo-1","demo-topic",1,"demo-a","demo-source-a",true);
    private static readonly Entry B=new("demo-2","demo-topic",1,"demo-b","demo-source-b",false);
    private static readonly Entry C=new("demo-3","demo-old-topic",2,"demo-c","demo-source-a",false);
    private static readonly Entry D=new("demo-4","demo-new-topic",1,"demo-d","demo-source-d",true);
    private RacSyntheticDocumentArchiveStore Store()=>new(root);
    public void Dispose()=>Directory.Delete(root,recursive:true);

    [Fact]
    public void Explicit_local_versions_describe_changed_added_missing_entries_and_group_states()
    {
        var store=Store();
        var prior=store.Save(Archive.Create([A,C]));
        var modified=A with{SourceId="demo-source-other"};
        var candidate=store.Save(Archive.Create([modified,B,D]));
        var report=Store().DescribeComparison(prior,candidate);
        Assert.Equal(prior,report.Summary.PriorEvidenceSha256);
        Assert.Equal(candidate,report.Summary.CandidateEvidenceSha256);
        Assert.False(report.Summary.IsAppendOnly);
        var changed=report.Entries.Single(x=>x.Id==A.Id);
        Assert.Equal("CHANGED",changed.Status);Assert.Equal(A,changed.Prior);Assert.Equal(modified,changed.Candidate);
        var added=report.Entries.Single(x=>x.Id==B.Id);
        Assert.Equal("ADDED",added.Status);Assert.Null(added.Prior);Assert.Equal(B,added.Candidate);
        var missing=report.Entries.Single(x=>x.Id==C.Id);
        Assert.Equal("MISSING",missing.Status);Assert.Equal(C,missing.Prior);Assert.Null(missing.Candidate);
        var introduced=report.Groups.Single(x=>x.Key.Topic=="demo-topic");
        Assert.Equal("CONFLICT_INTRODUCED",introduced.Status);
        Assert.Equal("SINGLE_VALUE",introduced.Prior!.Status);
        Assert.Equal("CONFLICTING_VALUES",introduced.Candidate!.Status);
        Assert.Equal(new[]{modified,B},introduced.Candidate.Values.SelectMany(v=>v.Evidence));
        var missingGroup=report.Groups.Single(x=>x.Key.Topic=="demo-old-topic");
        Assert.Equal("GROUP_MISSING",missingGroup.Status);Assert.Null(missingGroup.Candidate);
        var addedGroup=report.Groups.Single(x=>x.Key.Topic=="demo-new-topic");
        Assert.Equal("GROUP_ADDED",addedGroup.Status);Assert.Null(addedGroup.Prior);
        Assert.False(report.RecordsModified);Assert.False(report.IndependentValidationVerified);Assert.False(report.SelectionMade);
    }

    [Fact]
    public void Repeated_existing_conflict_stays_visible_on_both_sides_when_another_group_is_added()
    {
        var prior=Archive.Create([A,B]);
        var candidate=Archive.Append(prior,[D]);
        var report=Query.DescribeComparison(prior,candidate);
        Assert.Empty(report.Summary.NewConflicts);
        var group=report.Groups.Single(x=>x.Key.Topic=="demo-topic");
        Assert.Equal("CONFLICT_UNCHANGED",group.Status);
        Assert.Equal(2,group.Prior!.Values.Count);Assert.Equal(2,group.Candidate!.Values.Count);
        Assert.Equal(new[]{A,B},group.Prior.Values.SelectMany(v=>v.Evidence));
        Assert.Equal(new[]{A,B},group.Candidate.Values.SelectMany(v=>v.Evidence));
        Assert.False(report.SelectionMade);
    }

    [Fact]
    public void Conflict_no_longer_declared_is_not_an_autonomous_resolution()
    {
        var report=Query.DescribeComparison(Archive.Create([A,B]),Archive.Create([A]));
        var group=Assert.Single(report.Groups);
        Assert.Equal("CONFLICT_NO_LONGER_DECLARED",group.Status);
        Assert.Equal("CONFLICTING_VALUES",group.Prior!.Status);
        Assert.Equal("SINGLE_VALUE",group.Candidate!.Status);
        Assert.Equal(B,Assert.Single(report.Entries).Prior);
        Assert.Null(Assert.Single(report.Entries).Candidate);
        Assert.False(report.IndependentValidationVerified);Assert.False(report.SelectionMade);
    }

    [Fact]
    public void Changed_competing_declaration_keeps_both_values_and_provenance()
    {
        var changed=B with{DeclaredValidated=true};
        var report=Query.DescribeComparison(Archive.Create([A,B]),Archive.Create([A,changed]));
        var group=Assert.Single(report.Groups);
        Assert.Equal("CONFLICT_CHANGED",group.Status);
        Assert.Equal(new[]{A,B},group.Prior!.Values.SelectMany(v=>v.Evidence));
        Assert.Equal(new[]{A,changed},group.Candidate!.Values.SelectMany(v=>v.Evidence));
        Assert.False(report.SelectionMade);
    }

    [Fact]
    public void Canonical_digest_is_order_independent_and_directional()
    {
        var prior=Archive.Create([A,C]);var candidate=Archive.Create([A,B,D]);
        var first=Query.DescribeComparison(prior,candidate);
        var reordered=Query.DescribeComparison(Archive.Create([C,A]),Archive.Create([D,B,A]));
        Assert.Equal(first.EvidenceSha256,reordered.EvidenceSha256);
        Assert.NotEqual(first.EvidenceSha256,Query.DescribeComparison(candidate,prior).EvidenceSha256);
        var same=Query.DescribeComparison(prior,prior);
        Assert.Empty(same.Entries);Assert.All(same.Groups,x=>Assert.Equal("UNCHANGED",x.Status));
    }

    [Fact]
    public void Offline_export_contains_exact_identities_and_differences_without_mutating_archives_or_existing_destination()
    {
        var store=Store();var prior=store.Save(Archive.Create([A,C]));var candidate=store.Save(Archive.Create([A,B,D]));
        var sources=Directory.GetFiles(root).ToDictionary(x=>x,File.ReadAllBytes);
        var path=Path.Combine(root,"comparison.json");
        var expected=store.DescribeComparison(prior,candidate);
        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
            store.ExportComparisonJson(prior,candidate,output);
        var bytes=File.ReadAllBytes(path);
        using(var document=JsonDocument.Parse(bytes))
        {
            var report=document.RootElement.GetProperty("Report");
            var summary=report.GetProperty("Summary");
            Assert.Equal(prior,summary.GetProperty("PriorEvidenceSha256").GetString());
            Assert.Equal(candidate,summary.GetProperty("CandidateEvidenceSha256").GetString());
            Assert.Equal(expected.EvidenceSha256,report.GetProperty("EvidenceSha256").GetString());
            Assert.Equal(3,report.GetProperty("Entries").GetArrayLength());
            Assert.Equal(3,report.GetProperty("Groups").GetArrayLength());
            Assert.False(report.GetProperty("SelectionMade").GetBoolean());
        }
        using(var output=new FileStream(path,FileMode.Open,FileAccess.Write))
            Assert.Throws<ArgumentException>(()=>store.ExportComparisonJson(prior,candidate,output));
        Assert.Equal(bytes,File.ReadAllBytes(path));
        foreach(var source in sources)Assert.Equal(source.Value,File.ReadAllBytes(source.Key));
        using var unknown=new MemoryStream();
        Assert.Throws<FileNotFoundException>(()=>store.ExportComparisonJson(prior,new string('F',64),unknown));
        Assert.Equal(0,unknown.Length);
        Assert.Equal(3,Directory.GetFiles(root).Length);
    }

    [Fact]
    public void Versioned_offline_fixture_matches_the_existing_store_export_byte_for_byte()
    {
        var e=new Entry("demo-5","demo-other-topic",1,"demo-a","demo-source-a",false);
        var f=new Entry("demo-6","demo-other-topic",1,"demo-b","demo-source-b",false);
        var g=new Entry("demo-7","demo-introduced",2,"demo-c","demo-source-c",true);
        var h=new Entry("demo-8","demo-introduced",2,"demo-d","demo-source-d",false);
        var i=new Entry("demo-9","demo-static",1,"demo-a","demo-source-a",true);
        var store=Store();
        var prior=store.Save(Archive.Create([A,B,C,e,f,g,i]));
        var candidate=store.Save(Archive.Create([A,D,e,f with{DeclaredValidated=true},g,h,i]));
        var before=Directory.GetFiles(root).ToDictionary(x=>x,File.ReadAllBytes);
        using var output=new MemoryStream();
        store.ExportComparisonJson(prior,candidate,output);
        foreach(var file in before)Assert.Equal(file.Value,File.ReadAllBytes(file.Key));
        Assert.Equal(before.Count,Directory.GetFiles(root).Length);
        for(DirectoryInfo? dir=new(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
        {
            var path=Path.Combine(dir.FullName,"docs","fixtures","document-archive-comparison-v1.json");
            if(!File.Exists(path))continue;
            Assert.Equal(File.ReadAllBytes(path),output.ToArray());
            return;
        }
        Assert.Fail("Versioned fictional documentary comparison browser fixture is missing.");
    }
}