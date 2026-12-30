using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;
using Contract=RAC.Application.RacSyntheticDataContractComparison;
using Csv=RAC.Application.RacSyntheticExecutiveReport;
using Receipt=RAC.Application.RacSyntheticDeliveryReceiptAudit;

namespace RAC.Tests;

/// <summary>Local, offline document exchange assessment; no MCP/A2A client, server or external transport.</summary>
public sealed class RacSyntheticLocalDocumentExchangeAssessmentTests
{
    private static readonly DateTimeOffset At=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly RacExecutiveReportPeriods.Window Period=new(new(2026,12,1),new(2026,12,22));
    private static readonly Csv.MetricKey Key=new(Csv.Category.Operations,"demo-count","COUNT");
    private static readonly Csv.Request Request=new("SYNTHETIC_ONLY","PAPER_DEMO","demo-portfolio",Period,[Key]);
    private static Csv.Report Report()=>Csv.Build(Request,[new("PAPER_DEMO",Request.Portfolio,Period,Key,3m,true,new string('A',64))]);
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));

    [Fact]
    public void Stage_16_23_local_report_is_available_as_plain_data_without_tool_invocation()
    {
        var original=Report();
        Assert.NotNull(original.Csv);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(original);
        var restored=JsonSerializer.Deserialize<Csv.Report>(bytes)!;
        Assert.Equal(original.Csv,restored.Csv);
        Assert.Equal(original.EvidenceSha256,restored.EvidenceSha256);
        Assert.False(restored.ReportDelivered);
        Assert.False(restored.TradingAuthorized);
        Assert.False(restored.NotificationsAuthorized);
    }

    [Fact]
    public void Stage_16_23_declared_local_schema_optional_metadata_addition_is_comparable()
    {
        Contract.Field label=new("demo-label",Contract.FieldType.Text,true,false,80);
        var old=new Contract.Contract("demo-document",1,[label]);
        var next=new Contract.Contract("demo-document",2,[label,new("demo-note",Contract.FieldType.Text,false,true,80)]);
        var r=Contract.Compare("SYNTHETIC_ONLY",old,next);
        Assert.True(r.BackwardCompatible);
        Assert.False(r.DeploymentAuthorized);
        Assert.False(r.RegistryPersisted);
    }

    [Fact]
    public void Stage_16_23_incomplete_document_does_not_export_even_if_local_schema_is_available()
    {
        var missing=Csv.Build(Request,[]);
        Assert.Null(missing.Csv);
        Assert.Contains("MISSING_METRIC:demo-count",missing.Findings);
        Assert.False(missing.ReportDelivered);
    }

    [Fact]
    public void Stage_16_24_local_receipt_round_trip_preserves_digest_from_report_bytes()
    {
        var report=Report();
        var hash=Hash(Encoding.UTF8.GetBytes(report.Csv!));
        Receipt.Expected expected=new("demo-report","demo-local-document",At.AddMinutes(-10),hash);
        var declared=new Receipt.Receipt(expected.ReportId,expected.ChannelId,"RECORDED_DECLARATION",At.AddMinutes(-5),hash);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(declared);
        var restored=JsonSerializer.Deserialize<Receipt.Receipt>(bytes)!;
        var r=Receipt.Inspect("SYNTHETIC_ONLY",At,[expected],[restored]);
        Assert.Equal(1,r.MatchingDeclarations);
        Assert.False(r.DeliveryVerified);
        Assert.False(r.MessageSent);
        Assert.False(r.RetryScheduled);
    }

    [Fact]
    public void Stage_16_24_missing_receipt_remains_visible_without_delivery_or_retry()
    {
        var hash=Hash(Encoding.UTF8.GetBytes(Report().Csv!));
        Receipt.Expected expected=new("demo-report","demo-local-document",At.AddMinutes(-10),hash);
        var r=Receipt.Inspect("SYNTHETIC_ONLY",At,[expected],[]);
        Assert.Equal(1,r.MissingCount);
        Assert.Equal(0,r.MatchingDeclarations);
        Assert.False(r.MessageSent);
        Assert.False(r.RetryScheduled);
    }
}
