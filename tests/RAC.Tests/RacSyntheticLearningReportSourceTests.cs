using System.IO.Compression;
using RAC.Application;
using Source=RAC.Application.RacSyntheticLearningReportSource;
using Work=RAC.Application.RacSyntheticWorkRecordReview.Record;
using Doc=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;

namespace RAC.Tests;

public sealed class RacSyntheticLearningReportSourceTests
{
    private static readonly Window Window=new(new(2028,2,1),new(2028,3,1));
    private static readonly DateOnly Date=new(2028,2,5);
    private static Work[] WorkRows()=>[
        new("demo-w1","demo-project","demo-person-a","demo-skill","demo-skill","demo-tool",1,Date),
        new("demo-w2","demo-project","demo-person-b","demo-skill","demo-other","demo-tool",2,Date),
        new("demo-w3","demo-project","demo-person-a","demo-skill",null,"demo-tool",2,Date)];
    private static Source.Document[] Documents()=>[
        new(Date,new("demo-d1","demo-topic",1,"demo-a","demo-source-a",true)),
        new(Date,new("demo-d2","demo-topic",1,"demo-b","demo-source-b",false)),
        new(Date,new("demo-d3","demo-topic",2,"demo-c","demo-source-a",true)),
        new(Date,new("demo-d4","demo-topic",2,"demo-c","demo-source-b",false)),
        new(Date,new("demo-d5","demo-topic",3,"demo-c","demo-source-c",false))];
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(Work[] work,Source.Document[] docs)=>
        Source.Build("PAPER_DEMO","demo-executive",Window,work,docs);
    [Fact]
    public void Projects_work_declarations_and_document_review_without_asserting_competence()
    {
        var values=Build(WorkRows(),Documents()).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(10,values.Count);
        Assert.Equal(3m,values["demo-work-records"]);
        Assert.Equal(1m,values["demo-skill-declared-match"]);
        Assert.Equal(1m,values["demo-skill-declared-different"]);
        Assert.Equal(1m,values["demo-skill-declaration-missing"]);
        Assert.Equal(2m,values["demo-tool-version-pairs"]);
        Assert.Equal(5m,values["demo-document-records"]);
        Assert.Equal(1m,values["demo-document-single-groups"]);
        Assert.Equal(1m,values["demo-document-repeated-groups"]);
        Assert.Equal(1m,values["demo-document-conflicting-groups"]);
        Assert.Equal(2m,values["demo-document-declared-validated"]);
    }
    [Fact]
    public void Explicit_empty_populations_report_zero()
    {
        var rows=Build([],[]);
        Assert.Equal(10,rows.Count);
        Assert.All(rows,x=>Assert.Equal(0m,x.Value));
    }
    [Fact]
    public void Rejects_outside_period_duplicate_or_nonfictional_records()
    {
        var a=WorkRows();var b=Documents();
        Assert.Throws<ArgumentException>(()=>Build([a[0] with {RecordedOn=Window.EndExclusive}],b));
        Assert.Throws<ArgumentException>(()=>Build(a,[b[0] with {Date=Window.StartInclusive.AddDays(-1)}]));
        Assert.Throws<ArgumentException>(()=>Build([a[0],a[0]],b));
        Assert.Throws<ArgumentException>(()=>Build(a,[b[0],b[0]]));
        Assert.Throws<ArgumentException>(()=>Build([a[0] with {PersonRef="real-person"}],b));
    }
    [Fact]
    public void Evidence_is_canonical_and_date_change_is_visible_even_when_totals_match()
    {
        var a=WorkRows();var b=Documents();
        var first=Build(a,b);
        Assert.Equal(first,Build(a.Reverse().ToArray(),b.Reverse().ToArray()));
        b[0]=b[0] with {Date=Date.AddDays(1)};
        var changed=Build(a,b);
        Assert.Equal(first.Select(x=>x.Value),changed.Select(x=>x.Value));
        Assert.NotEqual(first[0].EvidenceSha256,changed[0].EvidenceSha256);
    }
    [Fact]
    public void Portal_learning_selection_includes_declared_hours_and_review_counts()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Learning]));
        Assert.NotNull(preview.Package.Zip);
        using var zip=new ZipArchive(new MemoryStream(preview.Package.Zip),ZipArchiveMode.Read);
        using var reader=new StreamReader(zip.GetEntry("executive-series-demo.csv")!.Open());
        var rows=reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x=>x.Split(',')).ToArray();
        Assert.Equal(38,rows.Length);
        Assert.Contains(rows,r=>r[2]=="2028-01-01"&&r[5]=="demo-document-conflicting-groups"&&r[7]=="1");
        Assert.Contains(rows,r=>r[2]=="2028-02-01"&&r[5]=="demo-skill-declaration-missing"&&r[7]=="1");
        Assert.Contains(rows,r=>r[2]=="2028-02-01"&&r[5]=="demo-learning-hours"&&r[7]=="4.5");
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.Package.TradingAuthorized);
    }
}
