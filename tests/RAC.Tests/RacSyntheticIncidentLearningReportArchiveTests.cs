using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;
using RAC.Infrastructure;
using Receipt = RAC.Application.RacTechnicalIncidentLearning;
using Source = RAC.Application.RacSyntheticIncidentReportSource;
using Report = RAC.Application.RacSyntheticIncidentLearningReport;
using Window = RAC.Application.RacExecutiveReportPeriods.Window;

namespace RAC.Tests;

public sealed class RacSyntheticIncidentLearningReportArchiveTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-incident-archive-").FullName;
    private static readonly DateOnly First=new(2028,2,1);
    private static readonly Window Period=new(First,First.AddDays(2));
    private static readonly DateTimeOffset Start=new(2028,2,1,0,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset Cutoff=Start.AddDays(2).AddHours(1);
    private static readonly Guid Recorder=Guid.Parse("00000000-0000-0000-0000-000000000011");
    private static readonly Guid Reviewer=Guid.Parse("00000000-0000-0000-0000-000000000012");
    private static readonly Guid Incident=Guid.Parse("00000000-0000-0000-0000-000000000021");
    private static string Hash(char c)=>new(c,64);
    private static Receipt.Receipt Review(DateTimeOffset reviewed)=>Receipt.Seal(new Receipt.Declaration(
        new RacBrainScope("DEPARTMENT","demo-engineering"),Incident,new string('a',40),Recorder,Reviewer,
        Hash('A'),Hash('B'),Hash('C'),Hash('D'),Hash('E'),Hash('F'),"PASSED","REVIEWED",
        Start,Start.AddMinutes(1),Start.AddMinutes(2),Start.AddMinutes(3),reviewed,reviewed.AddDays(2)));

    private static Source.Day[] Days()=>[new(First,[new("DEMO-A",0,3600,3600)]),new(First.AddDays(1),[])];
    private static Report.Binding Link(Receipt.Receipt? receipt)=>new("DEMO-A",Report.Category.Build,receipt);
    private static byte[] Export(IReadOnlyList<Report.Binding> links,DateTimeOffset? cutoff=null,Source.Day[]? days=null)
    {
        using var output=new MemoryStream();
        Report.ExportJson(output,"TRAINING_DEMO","demo-technical",Period,days??Days(),links,cutoff??Cutoff);
        return output.ToArray();
    }
    private RacSyntheticIncidentLearningReportArchiveStore Store()=>new(directory);
    private string Save(byte[] bytes)
    {
        using var input=new MemoryStream(bytes);return Store().Save(input);
    }
    public void Dispose()=>Directory.Delete(directory,recursive:true);

    [Fact]
    public void Stored_export_round_trip_preserves_exact_bytes_and_consultative_report()
    {
        var bytes=Export([Link(Review(Start.AddMinutes(4)))]);
        var identity=Save(bytes);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)),identity);
        var recovered=Store().Query(identity,Period,Cutoff);
        Assert.Equal(identity,recovered.ArchiveSha256);
        var view=recovered.Report;
        Assert.Equal(Period,view.Period);Assert.Equal(Cutoff,view.ReviewAsOfUtc);
        Assert.Equal(1,view.ReviewedCount);Assert.Equal(0,view.RejectedCount);
        Assert.Equal("REVIEWED",Assert.Single(view.Rows).ReviewDisposition);
        Assert.Equal(5,view.Metrics.Count);
        Assert.False(view.ReviewerAuthenticated);Assert.False(view.LessonValidated);
        Assert.Equal(bytes,File.ReadAllBytes(Assert.Single(Directory.GetFiles(directory))));
        var json=Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain(Recorder.ToString(),json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Reviewer.ToString(),json,StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Late_review_creates_distinct_later_version_and_never_overwrites_earlier_history()
    {
        var missing=Export([Link(null)]);
        var late=Review(Cutoff.AddHours(1));
        var old=Save(missing);
        Assert.Equal(old,Save(Export([Link(late)])));
        var laterCutoff=Cutoff.AddHours(2);
        var next=Save(Export([Link(late)],laterCutoff));
        Assert.NotEqual(old,next);
        var previous=Store().Query(old,Period,Cutoff).Report;
        var subsequent=Store().Query(next,Period,laterCutoff).Report;
        Assert.Null(previous.ReviewedCount);
        Assert.Equal("REVIEW_UNAVAILABLE",Assert.Single(previous.Rows).Status);
        Assert.Null(Assert.Single(previous.Rows).ReceiptSha256);
        Assert.Equal(1,subsequent.ReviewedCount);
        Assert.Equal(late.ReceiptSha256,Assert.Single(subsequent.Rows).ReceiptSha256);
        Assert.Equal(2,Directory.GetFiles(directory).Length);
    }

    [Fact]
    public void Same_canonical_export_is_idempotent_even_after_reordering_days()
    {
        var one=Export([Link(null)]);
        var two=Export([Link(null)],days:Days().Reverse().ToArray());
        Assert.Equal(one,two);
        var ids=new string[2];
        Parallel.Invoke(()=>ids[0]=Save(one),()=>ids[1]=Save(two));
        Assert.Equal(ids[0],ids[1]);
        Assert.Equal(ids[0],Save(one));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Known_zero_and_missing_review_totals_remain_distinct_on_reopen()
    {
        var zero=Save(Export([],days:[new(First,[]),new(First.AddDays(1),[])]));
        var unknown=Save(Export([]));
        var a=Store().Query(zero,Period,Cutoff).Report;
        var b=Store().Query(unknown,Period,Cutoff).Report;
        Assert.Equal(0,a.ReviewedCount);Assert.Empty(a.Rows);
        Assert.All(a.Metrics,x=>Assert.Equal(0m,x.Value));
        Assert.Null(b.ReviewedCount);Assert.Single(b.Rows);
        Assert.NotEqual(zero,unknown);
    }

    [Fact]
    public void Query_requires_known_identity_exact_period_and_cutoff_no_latest_fallback()
    {
        var id=Save(Export([]));var store=Store();
        Assert.Throws<FileNotFoundException>(()=>store.Query(Hash('F'),Period,Cutoff));
        Assert.Throws<ArgumentException>(()=>store.Query("demo-unknown",Period,Cutoff));
        Assert.Throws<ArgumentException>(()=>store.Query(id,new(First,First.AddDays(1)),Cutoff));
        Assert.Throws<ArgumentException>(()=>store.Query(id,Period,Cutoff.AddHours(1)));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Noncanonical_or_incomplete_fixture_export_is_refused_and_existing_file_is_never_replaced()
    {
        var bytes=Export([Link(Review(Start.AddMinutes(4)))]);
        var id=Save(bytes);var file=Assert.Single(Directory.GetFiles(directory));
        Assert.Throws<InvalidDataException>(()=>Save(bytes[..^1]));
        Assert.Throws<InvalidDataException>(()=>Save([..bytes,(byte)' ']));
        var changed=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("REVIEWED","REJECTED",StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(()=>Save(changed));
        Assert.Equal(bytes,File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(directory));
        // A deliberately invalid disposable fixture must never be silently replaced.
        File.WriteAllBytes(file,bytes[..^1]);
        Assert.Throws<InvalidDataException>(()=>Save(bytes));
        Assert.Throws<InvalidDataException>(()=>Store().Query(id,Period,Cutoff));
        Assert.Equal(bytes[..^1],File.ReadAllBytes(file));
    }

    [Fact]
    public void Comparison_preserves_missing_receipts_and_later_declared_review()
    {
        var prior=Save(Export([Link(null)]));
        var current=Save(Export([Link(Review(Cutoff.AddHours(1)))],Cutoff.AddHours(2)));
        var result=Store().Compare(prior,Period,Cutoff,current,Period,Cutoff.AddHours(2));
        Assert.Equal(prior,result.Prior.ArchiveSha256);
        Assert.Equal(current,result.Candidate.ArchiveSha256);
        Assert.Null(result.Prior.Report.ReviewedCount);
        Assert.Equal(1,result.Candidate.Report.ReviewedCount);
        var change=Assert.Single(result.Rows);
        Assert.Equal("CHANGED",change.Status);
        Assert.Null(change.Prior!.ReceiptSha256);
        Assert.NotNull(change.Candidate!.ReceiptSha256);
        Assert.Equal("REVIEW_UNAVAILABLE",change.Prior.Status);
        Assert.Equal("DECLARED_REVIEW_AVAILABLE",change.Candidate.Status);
        Assert.Equal(5,result.Metrics.Count);
        Assert.All(result.Metrics,x=>Assert.Equal(0m,x.Delta));
        Assert.False(result.CauseEstablished);
        Assert.False(result.SelectionMade);
    }

    [Fact]
    public void Comparison_distinguishes_explicit_zero_removed_event_and_reverse_direction()
    {
        var zero=Save(Export([],days:[new(First,[]),new(First.AddDays(1),[])]));
        var eventId=Save(Export([]));
        var store=Store();
        var first=store.Compare(zero,Period,Cutoff,eventId,Period,Cutoff);
        Assert.Equal(0,first.Prior.Report.ReviewedCount);
        Assert.Null(first.Candidate.Report.ReviewedCount);
        Assert.Equal("ADDED",Assert.Single(first.Rows).Status);
        Assert.Null(Assert.Single(first.Rows).Prior);
        Assert.Equal(1m,first.Metrics[0].Delta);
        var reverse=store.Compare(eventId,Period,Cutoff,zero,Period,Cutoff);
        Assert.Equal("MISSING",Assert.Single(reverse.Rows).Status);
        Assert.Null(Assert.Single(reverse.Rows).Candidate);
        Assert.Equal(-1m,reverse.Metrics[0].Delta);
    }

    [Fact]
    public void Comparison_demands_two_exact_identities_and_periods()
    {
        var id=Save(Export([]));var store=Store();
        Assert.Throws<FileNotFoundException>(()=>store.Compare(id,Period,Cutoff,Hash('F'),Period,Cutoff));
        Assert.Throws<ArgumentException>(()=>store.Compare(id,Period,Cutoff,id,Period,Cutoff.AddMinutes(1)));
        Assert.Throws<ArgumentException>(()=>store.Compare(id,new(First,First.AddDays(1)),Cutoff,id,Period,Cutoff));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Comparison_retains_expiry_changes_without_reassessment_and_does_not_mutate_files()
    {
        var review=Review(Start.AddMinutes(4));
        var early=Save(Export([Link(review)],Start.AddDays(2)));
        var late=Save(Export([Link(review)],Cutoff));
        var files=Directory.GetFiles(directory).ToDictionary(x=>x,File.ReadAllBytes);
        var result=Store().Compare(early,Period,Start.AddDays(2),late,Period,Cutoff);
        var row=Assert.Single(result.Rows);
        Assert.Equal("DECLARED_REVIEW_AVAILABLE",row.Prior!.Status);
        Assert.Equal("DECLARED_REVIEW_EXPIRED",row.Candidate!.Status);
        Assert.Equal(row.Prior.ReceiptSha256,row.Candidate.ReceiptSha256);
        Assert.Equal("CHANGED",row.Status);
        Assert.Equal(files.Count,Directory.GetFiles(directory).Length);
        foreach(var file in files)Assert.Equal(file.Value,File.ReadAllBytes(file.Key));
    }

    [Fact]
    public void Comparing_same_identity_yields_unchanged_metadata_and_zero_deltas()
    {
        var id=Save(Export([]));var result=Store().Compare(id,Period,Cutoff,id,Period,Cutoff);
        Assert.Equal("UNCHANGED",Assert.Single(result.Rows).Status);
        Assert.All(result.Metrics,x=>Assert.Equal(0m,x.Delta));
        Assert.Equal(result.Prior.ArchiveSha256,result.Candidate.ArchiveSha256);
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Comparison_rejects_different_scopes_and_periods_even_if_each_archive_is_valid()
    {
        var id=Save(Export([]));
        string Other(string scope,Window window,Source.Day[] days)
        {
            using var output=new MemoryStream();
            Report.ExportJson(output,"TRAINING_DEMO",scope,window,days,[],Cutoff);
            return Save(output.ToArray());
        }
        var other=Other("demo-other",Period,Days());
        Assert.Throws<ArgumentException>(()=>Store().Compare(id,Period,Cutoff,other,Period,Cutoff));
        var shorter=new Window(First,First.AddDays(1));
        var different=Other("demo-technical",shorter,[Days()[0]]);
        Assert.Throws<ArgumentException>(()=>Store().Compare(id,Period,Cutoff,different,shorter,Cutoff));
    }

    private byte[] ExportComparison(string before,DateTimeOffset beforeCutoff,string after,DateTimeOffset afterCutoff)
    {
        using var destination=new MemoryStream();
        Store().ExportComparisonJson(destination,before,Period,beforeCutoff,after,Period,afterCutoff);
        return destination.ToArray();
    }

    [Fact]
    public void Comparison_export_keeps_explicit_versions_cutoffs_receipt_declarations_and_flags()
    {
        var prior=Save(Export([Link(null)]));
        var laterCutoff=Cutoff.AddHours(2);
        var receipt=Review(Cutoff.AddHours(1));
        var candidate=Save(Export([Link(receipt)],laterCutoff));
        var files=Directory.GetFiles(directory).ToDictionary(x=>x,File.ReadAllBytes);
        var bytes=ExportComparison(prior,Cutoff,candidate,laterCutoff);

        using var document=JsonDocument.Parse(bytes);
        var root=document.RootElement;
        Assert.Equal("RAC_SYNTHETIC_INCIDENT_LEARNING_COMPARISON_EXPORT_V1",root.GetProperty("Schema").GetString());
        Assert.Equal("SYNTHETIC_ONLY",root.GetProperty("Scope").GetString());
        var report=root.GetProperty("Report");
        var before=report.GetProperty("Prior");
        var after=report.GetProperty("Candidate");
        Assert.Equal(prior,before.GetProperty("ArchiveSha256").GetString());
        Assert.Equal(candidate,after.GetProperty("ArchiveSha256").GetString());
        Assert.Equal(Store().Query(prior,Period,Cutoff).Report.EvidenceSha256,before.GetProperty("EvidenceSha256").GetString());
        Assert.Equal(Store().Query(candidate,Period,laterCutoff).Report.EvidenceSha256,after.GetProperty("EvidenceSha256").GetString());
        Assert.Equal(Cutoff,before.GetProperty("ReviewAsOfUtc").GetDateTimeOffset());
        Assert.Equal(laterCutoff,after.GetProperty("ReviewAsOfUtc").GetDateTimeOffset());
        Assert.Equal("2028-02-01",before.GetProperty("Period").GetProperty("StartInclusive").GetString());
        Assert.Equal("2028-02-03",after.GetProperty("Period").GetProperty("EndExclusive").GetString());
        Assert.Equal("TRAINING_DEMO",before.GetProperty("Environment").GetString());
        Assert.Equal("demo-technical",after.GetProperty("Portfolio").GetString());
        Assert.Equal(JsonValueKind.Null,before.GetProperty("ReviewedCount").ValueKind);
        Assert.Equal(1,after.GetProperty("ReviewedCount").GetInt32());
        Assert.Equal(0,after.GetProperty("RejectedCount").GetInt32());
        Assert.Equal(1,before.GetProperty("UnavailableReviewCount").GetInt32());
        Assert.Equal(0,after.GetProperty("UnavailableReviewCount").GetInt32());
        var row=Assert.Single(report.GetProperty("Rows").EnumerateArray());
        Assert.Equal("CHANGED",row.GetProperty("Status").GetString());
        Assert.Equal(JsonValueKind.Null,row.GetProperty("Prior").GetProperty("ReceiptSha256").ValueKind);
        Assert.Equal(receipt.ReceiptSha256,row.GetProperty("Candidate").GetProperty("ReceiptSha256").GetString());
        Assert.All(report.GetProperty("Metrics").EnumerateArray(),metric=>Assert.Equal(0m,metric.GetProperty("Delta").GetDecimal()));
        Assert.False(report.GetProperty("CauseEstablished").GetBoolean());
        Assert.False(report.GetProperty("SelectionMade").GetBoolean());
        foreach(var version in new[]{before,after})
        foreach(var flag in new[]{"SourceAuthenticityVerified","ReviewerAuthenticated","LessonValidated","DeploymentAuthorized"})
            Assert.False(version.GetProperty(flag).GetBoolean());
        var json=Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain(Recorder.ToString(),json,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Reviewer.ToString(),json,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(bytes,ExportComparison(prior,Cutoff.ToOffset(TimeSpan.FromHours(-4)),candidate,laterCutoff));
        Assert.Equal(files.Count,Directory.GetFiles(directory).Length);
        foreach(var file in files)Assert.Equal(file.Value,File.ReadAllBytes(file.Key));
    }

    [Fact]
    public void Comparison_export_keeps_zero_distinct_from_unknown_and_direction()
    {
        var zero=Save(Export([],days:[new(First,[]),new(First.AddDays(1),[])]));
        var unknown=Save(Export([]));
        using var forward=JsonDocument.Parse(ExportComparison(zero,Cutoff,unknown,Cutoff));
        var first=forward.RootElement.GetProperty("Report");
        Assert.Equal(0,first.GetProperty("Prior").GetProperty("ReviewedCount").GetInt32());
        Assert.Equal(JsonValueKind.Null,first.GetProperty("Candidate").GetProperty("ReviewedCount").ValueKind);
        var added=Assert.Single(first.GetProperty("Rows").EnumerateArray());
        Assert.Equal("ADDED",added.GetProperty("Status").GetString());
        Assert.Equal(JsonValueKind.Null,added.GetProperty("Prior").ValueKind);
        Assert.Equal(1m,first.GetProperty("Metrics")[0].GetProperty("Delta").GetDecimal());

        using var reverse=JsonDocument.Parse(ExportComparison(unknown,Cutoff,zero,Cutoff));
        var second=reverse.RootElement.GetProperty("Report");
        var removed=Assert.Single(second.GetProperty("Rows").EnumerateArray());
        Assert.Equal("MISSING",removed.GetProperty("Status").GetString());
        Assert.Equal(JsonValueKind.Null,removed.GetProperty("Candidate").ValueKind);
        Assert.Equal(-1m,second.GetProperty("Metrics")[0].GetProperty("Delta").GetDecimal());
    }

    [Fact]
    public void Comparison_export_rejects_wrong_selection_and_preserves_destination()
    {
        var identity=Save(Export([]));
        var store=Store();
        using var empty=new MemoryStream();
        Assert.Throws<FileNotFoundException>(()=>store.ExportComparisonJson(empty,identity,Period,Cutoff,Hash('F'),Period,Cutoff));
        Assert.Throws<ArgumentException>(()=>store.ExportComparisonJson(empty,identity,Period,Cutoff,identity,Period,Cutoff.AddMinutes(1)));
        Assert.Throws<ArgumentException>(()=>store.ExportComparisonJson(empty,identity,new(First,First.AddDays(1)),Cutoff,identity,Period,Cutoff));
        Assert.Equal(0L,empty.Length);
        empty.Position=1;
        Assert.Throws<ArgumentException>(()=>store.ExportComparisonJson(empty,identity,Period,Cutoff,identity,Period,Cutoff));
        Assert.Equal(0L,empty.Length);
        using var existing=new MemoryStream();
        existing.WriteByte(42);
        existing.Position=0;
        Assert.Throws<ArgumentException>(()=>store.ExportComparisonJson(existing,identity,Period,Cutoff,identity,Period,Cutoff));
        Assert.Equal(new byte[]{42},existing.ToArray());
        Assert.Single(Directory.GetFiles(directory));
    }
}