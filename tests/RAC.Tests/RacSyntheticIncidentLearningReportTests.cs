using System.Text.Json;
using RAC.Application;
using Receipt = RAC.Application.RacTechnicalIncidentLearning;
using Source = RAC.Application.RacSyntheticIncidentReportSource;
using Report = RAC.Application.RacSyntheticIncidentLearningReport;
using Window = RAC.Application.RacExecutiveReportPeriods.Window;

namespace RAC.Tests;

public sealed class RacSyntheticIncidentLearningReportTests : IDisposable
{
    private readonly string directory=Directory.CreateTempSubdirectory("rac-incident-report-").FullName;
    private static readonly DateOnly First=new(2028,2,1);
    private static readonly Window Period=new(First,First.AddDays(2));
    private static readonly DateTimeOffset Start=new(2028,2,1,0,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset Cutoff=Start.AddDays(2).AddHours(1);
    private static readonly Guid Recorder=Guid.Parse("00000000-0000-0000-0000-000000000011");
    private static readonly Guid Reviewer=Guid.Parse("00000000-0000-0000-0000-000000000012");
    private static readonly Guid IncidentA=Guid.Parse("00000000-0000-0000-0000-000000000021");
    private static readonly Guid IncidentB=Guid.Parse("00000000-0000-0000-0000-000000000022");
    private static string Hash(char c)=>new(c,64);
    private static Receipt.Declaration Declare(Guid id,DateTimeOffset time,bool positive=true)=>new(
        new RacBrainScope("DEPARTMENT","demo-engineering"),id,new string('a',40),Recorder,Reviewer,
        Hash('A'),Hash('B'),Hash('C'),Hash('D'),Hash('E'),positive?Hash('F'):null,
        positive?"PASSED":"FAILED",positive?"REVIEWED":"REJECTED",time,time.AddMinutes(1),
        time.AddMinutes(2),time.AddMinutes(3),time.AddMinutes(4),time.AddDays(10));

    private static Source.Day[] Days()=>[
        new(First,[new("DEMO-A",0,7200,3600),new("DEMO-B",3600,10800,7200)]),
        new(First.AddDays(1),[new("DEMO-C",0,3600,3600)])];
    private static Report.Binding A()=>new("DEMO-A",Report.Category.Build,Receipt.Seal(Declare(IncidentA,Start)));
    private static Report.Binding B()=>new("DEMO-B",Report.Category.Test,Receipt.Seal(Declare(IncidentB,Start.AddHours(1),false)));
    private static Report.View Build(IReadOnlyList<Report.Binding> links,Source.Day[]? days=null)=>
        Report.Build("TRAINING_DEMO","demo-technical",Period,days??Days(),links,Cutoff);
    public void Dispose()=>Directory.Delete(directory,recursive:true);

    [Fact]
    public void Existing_period_metrics_and_declared_review_states_reconcile_without_inventing_missing_review()
    {
        var report=Build([A(),B()]);
        Assert.Equal(3,report.Rows.Count);
        Assert.Equal(3m,report.Metrics.Single(x=>x.Metric.Name=="demo-incidents").Value);
        Assert.Equal(4m,report.Metrics.Single(x=>x.Metric.Name=="demo-unavailable-hours").Value);
        var a=report.Rows.Single(x=>x.EventId=="DEMO-A");
        Assert.Equal(Report.Category.Build,a.DeclaredCategory);
        Assert.Equal("DECLARED_REVIEW_AVAILABLE",a.Status);
        Assert.Equal("PASSED",a.TestOutcome);
        Assert.Equal("REVIEWED",a.ReviewDisposition);
        Assert.Equal(A().Review!.ReceiptSha256,a.ReceiptSha256);
        var b=report.Rows.Single(x=>x.EventId=="DEMO-B");
        Assert.Equal("FAILED",b.TestOutcome);
        Assert.Equal("REJECTED",b.ReviewDisposition);
        var c=report.Rows.Single(x=>x.EventId=="DEMO-C");
        Assert.Equal("BINDING_UNDECLARED",c.Status);
        Assert.Null(c.DeclaredCategory);Assert.Null(c.ReceiptSha256);Assert.Null(c.ReviewDisposition);
        Assert.Equal(1,report.KnownReviewedCount);Assert.Equal(1,report.KnownRejectedCount);
        Assert.Equal(1,report.UnavailableReviewCount);
        Assert.Null(report.ReviewedCount);Assert.Null(report.RejectedCount);
        Assert.False(report.SourceAuthenticityVerified);Assert.False(report.ReviewerAuthenticated);
        Assert.False(report.DeploymentAuthorized);Assert.False(report.LessonValidated);
    }

    [Fact]
    public void Explicit_zero_incidents_and_unknown_reviews_have_distinct_totals()
    {
        var empty=Build([], [new(First,[]),new(First.AddDays(1),[])]);
        Assert.Empty(empty.Rows);Assert.Equal(0,empty.ReviewedCount);Assert.Equal(0,empty.RejectedCount);
        Assert.All(empty.Metrics,row=>Assert.Equal(0m,row.Value));
        var unknown=Build([new("DEMO-A",Report.Category.Documentation,null)]);
        Assert.Equal(3,unknown.UnavailableReviewCount);
        Assert.Equal("REVIEW_UNAVAILABLE",unknown.Rows.Single(x=>x.EventId=="DEMO-A").Status);
        Assert.Null(unknown.ReviewedCount);Assert.Null(unknown.RejectedCount);
        Assert.Equal(0,unknown.KnownReviewedCount);
    }

    [Fact]
    public void Future_receipt_does_not_disclose_disposition_or_change_earlier_view()
    {
        var missing=Build([new("DEMO-A",Report.Category.Build,null)]);
        var future=Receipt.Seal(Declare(IncidentA,Start) with{ReviewedUtc=Cutoff.AddHours(1),ExpiresUtc=Cutoff.AddDays(1)});
        var replay=Build([new("DEMO-A",Report.Category.Build,future)]);
        Assert.Equal(missing.EvidenceSha256,replay.EvidenceSha256);
        var a=replay.Rows.Single(x=>x.EventId=="DEMO-A");
        Assert.Equal("REVIEW_UNAVAILABLE",a.Status);
        Assert.Null(a.ReceiptSha256);Assert.Null(a.TestOutcome);Assert.Null(a.ReleaseCommit);
    }

    [Fact]
    public void Expired_receipt_preserves_historical_declared_disposition_without_current_validity()
    {
        var expired=Receipt.Seal(Declare(IncidentA,Start) with{ExpiresUtc=Cutoff});
        var report=Build([new("DEMO-A",Report.Category.Performance,expired)]);
        var a=report.Rows.Single(x=>x.EventId=="DEMO-A");
        Assert.Equal("DECLARED_REVIEW_EXPIRED",a.Status);
        Assert.Equal("REVIEWED",a.ReviewDisposition);
        Assert.Equal(expired.ReceiptSha256,a.ReceiptSha256);
        Assert.Equal(1,report.KnownReviewedCount);
        Assert.False(report.LessonValidated);
        Assert.NotEqual(Build([A()]).EvidenceSha256,report.EvidenceSha256);
    }

    [Fact]
    public void Unknown_or_duplicate_links_and_mismatched_receipt_declarations_are_rejected()
    {
        Assert.Throws<ArgumentException>(()=>Build([A(),A()]));
        Assert.Throws<ArgumentException>(()=>Build([A() with{EventId="DEMO-UNKNOWN"}]));
        Assert.Throws<ArgumentException>(()=>Build([A() with{Category=(Report.Category)999}]));
        Assert.Throws<ArgumentException>(()=>Build([A() with{Review=A().Review! with{ReceiptSha256=Hash('0')}}]));
        Assert.Throws<ArgumentException>(()=>Build([new("DEMO-A",Report.Category.Build,
            Receipt.Seal(Declare(IncidentA,Start.AddSeconds(1))))]));
        Assert.Throws<ArgumentException>(()=>Build([new("DEMO-A",Report.Category.Build,
            Receipt.Seal(Declare(IncidentA,Start) with{Scope=new RacBrainScope("DEPARTMENT","other")}))]));
        Assert.Throws<ArgumentException>(()=>Build([A(),new("DEMO-B",Report.Category.Test,
            Receipt.Seal(Declare(IncidentA,Start.AddHours(1),false)))]));
        Assert.Throws<ArgumentException>(()=>Build([], [Days()[0]]));
    }

    [Fact]
    public void Local_report_exports_exact_selected_metadata_without_personal_ids_and_does_not_overwrite()
    {
        var expected=Build([A(),B()]);
        var path=Path.Combine(directory,"review.json");
        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
            Report.ExportJson(output,"TRAINING_DEMO","demo-technical",Period,Days(),[B(),A()],Cutoff);
        var bytes=File.ReadAllBytes(path);
        using(var json=JsonDocument.Parse(bytes))
        {
            var view=json.RootElement.GetProperty("Report");
            Assert.Equal(expected.EvidenceSha256,view.GetProperty("EvidenceSha256").GetString());
            Assert.Equal(3,view.GetProperty("Rows").GetArrayLength());
            Assert.Equal(5,view.GetProperty("Metrics").GetArrayLength());
            Assert.Equal(JsonValueKind.Null,view.GetProperty("ReviewedCount").ValueKind);
        }
        var text=File.ReadAllText(path);
        Assert.DoesNotContain(Recorder.ToString(),text,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Reviewer.ToString(),text,StringComparison.OrdinalIgnoreCase);
        using(var output=new FileStream(path,FileMode.Open,FileAccess.Write))
            Assert.Throws<ArgumentException>(()=>Report.ExportJson(output,"TRAINING_DEMO","demo-technical",Period,Days(),[],Cutoff));
        Assert.Equal(bytes,File.ReadAllBytes(path));
    }
}