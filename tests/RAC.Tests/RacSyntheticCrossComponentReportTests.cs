using System.Security.Cryptography;
using System.Text.Json;
using RAC.Application;
using Csv=RAC.Application.RacSyntheticExecutiveReport;
using Portfolio=RAC.Application.RacSyntheticPortfolioReferenceReview;
using Fiscal=RAC.Application.RacSyntheticFiscalReferenceTimeline;
using Exposure=RAC.Application.RacSyntheticExposureReport;
using Models=RAC.Application.RacSyntheticModelMetadataComparison;
using Docs=RAC.Application.RacSyntheticDocumentRevisionReview;
using Archive=RAC.Application.RacSyntheticArchiveCategorySummary;
using Retention=RAC.Application.RacSyntheticRetentionCalendar;
using Notice=RAC.Application.RacSyntheticRegulatoryNoticeInventory;

namespace RAC.Tests;

/// <summary>Offline cross-component projection of declared fictional metrics into a CSV.
/// Not PAPER runtime integration or independent homologation.</summary>
public sealed class RacSyntheticCrossComponentReportTests
{
    private static readonly DateOnly Day=new(2026,12,31);
    private static readonly RacExecutiveReportPeriods.Window Period=new(new(2026,12,1),new(2027,1,1));
    private static string Hash<T>(T report)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(report)));

    private static void Check(string portfolio,RacExecutiveReportPeriods.Window period,
        (Csv.MetricKey Key,decimal Value,string Digest) first,(Csv.MetricKey Key,decimal Value,string Digest) second)
    {
        var plan=new Csv.Request("SYNTHETIC_ONLY","PAPER_DEMO",portfolio,period,[first.Key,second.Key]);
        Csv.Observation Row((Csv.MetricKey Key,decimal Value,string Digest) x)=>
            new("PAPER_DEMO",portfolio,period,x.Key,x.Value,true,x.Digest);
        var rows=new[]{Row(first),Row(second)};
        var report=Csv.Build(plan,rows);
        Assert.Equal("DECLARED_REPORT_ONLY",report.Status);
        Assert.NotNull(report.Csv);
        Assert.Contains(first.Digest,report.Csv);
        Assert.Contains(second.Digest,report.Csv);
        Assert.Equal(3,report.Csv!.Split('\n',StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal(report.EvidenceSha256,Csv.Build(plan,rows.Reverse().ToArray()).EvidenceSha256);
        var missing=Csv.Build(plan,[rows[0]]);
        Assert.Null(missing.Csv);
        Assert.Contains("MISSING_METRIC:"+second.Key.Name,missing.Findings);
        Assert.False(report.RealDataVerified);
        Assert.False(report.ReportDelivered);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.NotificationsAuthorized);
    }
    private static Csv.MetricKey Count(Csv.Category category,string name)=>new(category,name,"COUNT");

    [Fact]
    public void Stage_17_29_registry_and_reference_review_feed_documentary_csv()
    {
        var registry=new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A","Fictional A",new(2026,12,1,0,0,0,TimeSpan.Zero));
        var current=Assert.Single(registry.List());
        var references=Enum.GetValues<Portfolio.Metric>().Select(m=>new Portfolio.Reference(m,10m,15m,5m)).ToArray();
        var review=Portfolio.Evaluate(current.Id,references);
        Assert.Equal(current.Id,review.FictionalPortfolio);
        Assert.False(review.RiskChangeAuthorized);
        Check("demo-stage-17",Period,
            (Count(Csv.Category.Assets,"demo-portfolios"),registry.List().Count,Hash(registry.List())),
            (Count(Csv.Category.Risks,"demo-reference-count"),review.Rows.Count,Hash(review)));
    }

    [Fact]
    public void Stage_18_29_exposure_and_fiscal_reference_coverage_feed_documentary_csv()
    {
        var exposure=Exposure.Evaluate([new("SYNTH_A","SYNTH_1","EQUITY",100m)],[]);
        var fiscal=Fiscal.Inspect("DEMO-REGION-A","DEMO-CLASS-A",Day,
            [new("DEMO-REGION-A","DEMO-CLASS-A","DEMO-REF-1",Period.StartInclusive,Period.EndExclusive,Day)]);
        Assert.False(exposure.TradingAuthorized);
        Assert.Equal("SYNTHETIC_ONLY",fiscal.Scope);
        Check("demo-stage-18",Period,
            (Count(Csv.Category.Assets,"demo-accounts"),exposure.ByAccount.Count,Hash(exposure)),
            (Count(Csv.Category.Taxes,"demo-references"),fiscal.MatchingCount,Hash(fiscal)));
    }

    [Fact]
    public void Stage_19_29_model_and_document_metadata_feed_documentary_csv()
    {
        var models=Models.Compare("SYNTHETIC_ONLY",
            [new("demo-alpha",1,"demo-license-a",new string('A',64),4096,2048)]);
        var docs=Docs.Review("SYNTHETIC_ONLY",
            [new("demo-entry","demo-topic",1,"demo-value","demo-source-a",false)]);
        Assert.False(models.ModelExecuted);
        Assert.False(models.SelectionAuthorized);
        Assert.False(docs.IndependentValidationVerified);
        Check("demo-stage-19",Period,
            (Count(Csv.Category.Learning,"demo-model-records"),models.Rows.Count,models.EvidenceSha256),
            (Count(Csv.Category.Learning,"demo-document-revisions"),docs.Groups.Count,docs.EvidenceSha256));
    }

    [Fact]
    public void Stage_20_29_archive_inventory_and_retention_review_feed_documentary_csv()
    {
        var archive=Archive.Summarize([new("DEMO-A","HISTORICAL",120)]);
        var retention=Retention.Review("SYNTHETIC_ONLY",Day,
            [new("demo-a",Retention.Category.Audit,Period.StartInclusive,30,true)]);
        Assert.False(retention.DeletionAuthorized);
        Assert.Equal(1,retention.ProtectedCount);
        Check("demo-stage-20",Period,
            (Count(Csv.Category.Operations,"demo-archive-count"),archive.TotalCount,Hash(archive)),
            (Count(Csv.Category.Operations,"demo-protected-records"),retention.ProtectedCount,retention.EvidenceSha256));
    }

    [Fact]
    public void Stage_21_29_calendar_notice_inventory_and_csv_share_completed_report_period()
    {
        var window=Assert.Single(RacExecutiveReportPeriods.Build(RacExecutiveReportPeriods.Cadence.Monthly,new(2027,1,1),1).Windows);
        Assert.Equal(Period,window);
        var notices=Notice.Inspect(window.EndExclusive.AddDays(-1),
            [new("DEMO-SOURCE-A","DEMO-NOTICE-A",1,window.StartInclusive,Day,Day)]);
        Assert.Equal(1,notices.PublishedCount);
        Check("demo-stage-21",window,
            (Count(Csv.Category.Operations,"demo-published-notices"),notices.PublishedCount,Hash(notices)),
            (Count(Csv.Category.Operations,"demo-reviewed-notices"),notices.DeclaredReviewedCount,Hash(notices)));
    }
}
