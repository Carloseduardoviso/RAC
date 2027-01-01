using System.Text.Json;
using RAC.Application;
using Xunit.Abstractions;
using Archive=RAC.Application.RacSyntheticIncidentLearningReportArchive;
using Receipt=RAC.Application.RacTechnicalIncidentLearning;
using Report=RAC.Application.RacSyntheticIncidentLearningReport;
using Source=RAC.Application.RacSyntheticIncidentReportSource;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;

namespace RAC.Tests;

/// <summary>Emits only a deterministic, fictional comparison through xUnit output.
/// No databases, directories, file writes, services or real incident data.</summary>
public sealed class RacSyntheticIncidentComparisonFixtureTests(ITestOutputHelper output)
{
    private static readonly DateOnly First=new(2028,2,1);
    private static readonly Window Period=new(First,First.AddDays(2));
    private static readonly DateTimeOffset Start=new(2028,2,1,0,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset Cutoff=Start.AddDays(2).AddHours(1);
    private static string Hash(char c)=>new(c,64);

    private static Report.Binding Rejected(string eventId,string incidentId,DateTimeOffset incidentTime,Report.Category category)
    {
        var receipt=Receipt.Seal(new Receipt.Declaration(new RacBrainScope("DEPARTMENT","demo-engineering"),
            Guid.Parse(incidentId),new string('a',40),
            Guid.Parse("00000000-0000-0000-0000-000000000011"),
            Guid.Parse("00000000-0000-0000-0000-000000000012"),
            Hash('A'),Hash('B'),Hash('C'),Hash('D'),Hash('E'),null,"FAILED","REJECTED",
            incidentTime,incidentTime.AddMinutes(1),incidentTime.AddMinutes(2),incidentTime.AddMinutes(3),
            incidentTime.AddMinutes(4),incidentTime.AddDays(10)));
        return new(eventId,category,receipt);
    }

    private static Archive.Snapshot Snapshot(IReadOnlyList<Source.Day> days,IReadOnlyList<Report.Binding> bindings,DateTimeOffset cutoff)
    {
        using var bytes=new MemoryStream();
        Report.ExportJson(bytes,"TRAINING_DEMO","demo-technical",Period,days,bindings,cutoff);
        bytes.Position=0;
        return Archive.Read(bytes);
    }

    private static byte[] Fixture(bool reverseInputOrder)
    {
        var a=Rejected("DEMO-A","00000000-0000-0000-0000-000000000021",Start,Report.Category.Build);
        var b=Rejected("DEMO-B","00000000-0000-0000-0000-000000000022",Start.AddMinutes(30),Report.Category.Test);
        var c=Rejected("DEMO-C","00000000-0000-0000-0000-000000000023",Start.AddDays(1),Report.Category.Documentation);
        Source.Day[] priorDays=[
            new(First,[new("DEMO-A",0,3600,3600),new("DEMO-B",1800,3600,1800)]),
            new(First.AddDays(1),[new("DEMO-C",0,3600,3600)])];
        Source.Day[] candidateDays=[
            new(First,[new("DEMO-A",0,3600,3600),new("DEMO-B",1800,5400,1800)]),
            new(First.AddDays(1),[new("DEMO-D",0,7201,3600)])];
        Report.Binding[] priorBindings=[a,b,c];
        Report.Binding[] candidateBindings=[a,b with{Review=null}];
        Source.Day[] Order(Source.Day[] days)=>reverseInputOrder
            ?days.Reverse().Select(day=>day with{Intervals=day.Intervals.Reverse().ToArray()}).ToArray():days;
        var prior=Snapshot(Order(priorDays),reverseInputOrder?priorBindings.Reverse().ToArray():priorBindings,Cutoff);
        var candidate=Snapshot(Order(candidateDays),reverseInputOrder?candidateBindings.Reverse().ToArray():candidateBindings,Cutoff.AddHours(1));
        using var destination=new MemoryStream();
        Archive.ExportComparisonJson(destination,prior,candidate);
        return destination.ToArray();
    }

    [Fact]
    public void Emit_deterministic_comparison_fixture_for_offline_consumer()
    {
        var bytes=Fixture(false);
        Assert.Equal(bytes,Fixture(true));
        using var document=JsonDocument.Parse(bytes);
        var root=document.RootElement;
        Assert.Equal("RAC_SYNTHETIC_INCIDENT_LEARNING_COMPARISON_EXPORT_V1",root.GetProperty("Schema").GetString());
        Assert.Equal("SYNTHETIC_ONLY",root.GetProperty("Scope").GetString());
        var report=root.GetProperty("Report");
        var prior=report.GetProperty("Prior");
        var candidate=report.GetProperty("Candidate");
        Assert.NotEqual(prior.GetProperty("ArchiveSha256").GetString(),candidate.GetProperty("ArchiveSha256").GetString());
        Assert.Equal(Cutoff,prior.GetProperty("ReviewAsOfUtc").GetDateTimeOffset());
        Assert.Equal(Cutoff.AddHours(1),candidate.GetProperty("ReviewAsOfUtc").GetDateTimeOffset());
        Assert.Equal(0,prior.GetProperty("ReviewedCount").GetInt32());
        Assert.Equal(3,prior.GetProperty("RejectedCount").GetInt32());
        Assert.Equal(JsonValueKind.Null,candidate.GetProperty("ReviewedCount").ValueKind);
        Assert.Equal(JsonValueKind.Null,candidate.GetProperty("RejectedCount").ValueKind);
        Assert.Equal(1,candidate.GetProperty("KnownRejectedCount").GetInt32());
        Assert.Equal(2,candidate.GetProperty("UnavailableReviewCount").GetInt32());
        var rows=report.GetProperty("Rows").EnumerateArray().ToArray();
        Assert.Equal(new[]{"DEMO-A","DEMO-B","DEMO-C","DEMO-D"},rows.Select(row=>row.GetProperty("EventId").GetString()));
        Assert.Equal(new[]{"UNCHANGED","CHANGED","MISSING","ADDED"},rows.Select(row=>row.GetProperty("Status").GetString()));
        Assert.Equal(JsonValueKind.Null,rows[1].GetProperty("Candidate").GetProperty("ReceiptSha256").ValueKind);
        Assert.Equal(JsonValueKind.Null,rows[2].GetProperty("Candidate").ValueKind);
        Assert.Equal(JsonValueKind.Null,rows[3].GetProperty("Prior").ValueKind);
        Assert.Equal(new[]{0m,1.500278m,0m,0m,2m},
            report.GetProperty("Metrics").EnumerateArray().Select(metric=>metric.GetProperty("Delta").GetDecimal()));
        Assert.False(report.GetProperty("CauseEstablished").GetBoolean());
        Assert.False(report.GetProperty("SelectionMade").GetBoolean());
        foreach(var side in new[]{prior,candidate})
        foreach(var flag in new[]{"SourceAuthenticityVerified","ReviewerAuthenticated","LessonValidated","DeploymentAuthorized"})
            Assert.False(side.GetProperty(flag).GetBoolean());

        // Use detailed console logger or TRX output to collect this exact byte stream;
        // a regular suite run never writes a fixture file or needs an output path.
        output.WriteLine("RAC_INCIDENT_COMPARISON_FIXTURE_BASE64="+Convert.ToBase64String(bytes));
    }
}
