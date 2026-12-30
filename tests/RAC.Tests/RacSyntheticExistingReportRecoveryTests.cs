using System.Security.Cryptography;
using System.Text.Json;
using RAC.Application;
using Exposure=RAC.Application.RacSyntheticExposureReport;
using Corr=RAC.Application.RacCorrelationIntelligence;
using Archive=RAC.Application.RacSyntheticArchiveCategorySummary;
using Notices=RAC.Application.RacSyntheticRegulatoryNoticeInventory;

namespace RAC.Tests;

/// <summary>Recovery exercises of serialized read-only factual reports from existing fictional fixtures.
/// No running module, authorization, deployment or production files are involved.</summary>
public sealed class RacSyntheticExistingReportRecoveryTests
{
    private static readonly DateTimeOffset At=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static void RoundTrip<T>(Func<T> baseline,Func<T> revised,Func<T> independent)
    {
        var directory=Path.Combine(Path.GetTempPath(),"rac-report-recovery-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var report=Path.Combine(directory,"report.json");
            var backup=Path.Combine(directory,"baseline.json");
            var neighbor=Path.Combine(directory,"independent.json");
            var original=JsonSerializer.SerializeToUtf8Bytes(baseline());
            var separate=JsonSerializer.SerializeToUtf8Bytes(independent());
            File.WriteAllBytes(report,original);
            File.WriteAllBytes(neighbor,separate);
            File.Copy(report,backup);
            File.WriteAllBytes(report,JsonSerializer.SerializeToUtf8Bytes(revised()));
            Assert.NotEqual(Digest(original),Digest(File.ReadAllBytes(report)));
            Assert.Equal(separate,File.ReadAllBytes(neighbor));
            File.Copy(backup,report,overwrite:true);
            Assert.Equal(original,File.ReadAllBytes(report));
            Assert.Equal(Digest(original),Digest(File.ReadAllBytes(report)));
            Assert.Equal(original,JsonSerializer.SerializeToUtf8Bytes(baseline()));
            Assert.Equal(separate,JsonSerializer.SerializeToUtf8Bytes(independent()));
            Assert.Equal(separate,File.ReadAllBytes(neighbor));
        }
        finally { Directory.Delete(directory,recursive:true); }
    }

    [Fact]
    public void Stage_11_18_exposure_report_recovers_without_affecting_another_fictional_account()
    {
        Exposure.Report Run(decimal value)=>Exposure.Evaluate([new("SYNTH_A","SYNTH_1","EQUITY",value)],[]);
        Exposure.Report Other()=>Exposure.Evaluate([new("SYNTH_B","SYNTH_2","CASH",200m)],[]);
        Assert.Equal(100m,Run(100m).Total);
        Assert.False(Run(100m).TradingAuthorized);
        RoundTrip(()=>Run(100m),()=>Run(125m),Other);
    }

    [Fact]
    public void Stage_12_20_historical_correlation_report_recovers_with_unchanged_second_report()
    {
        decimal[] values=[-.04m,-.02m,0,.02m,.04m];
        Corr.Series Series(string id,decimal[] input)=>new(id,"FACTOR","BRL","daily-simple-net",new string('A',64),
            input.Select((value,index)=>{
                var end=At.AddDays(index-input.Length+1).AddHours(-1);
                return new Corr.Observation(end,end.AddMinutes(15),value);
            }).ToArray());
        Corr.Result Run(string suffix,bool opposite)=>Corr.Analyze(Series("demo-a-"+suffix,values),
            Series("demo-b-"+suffix,opposite?values.Select(x=>-x).ToArray():values),
            TimeSpan.FromDays(1),5,-.02m,At,TimeSpan.FromDays(2));
        Assert.False(Run("a",false).TradingAuthorized);
        RoundTrip(()=>Run("a",false),()=>Run("a",true),()=>Run("b",false));
    }

    [Fact]
    public void Stage_14_25_cash_exposure_report_recovers_with_distinct_fictional_account()
    {
        RacFxCashExposureReport Run(string account,decimal usd)
        {
            RacTreasuryAccount[] entries=[new("broker-demo",account,"BRL",1000,1000,At),
                new("broker-demo",account,"USD",usd,usd,At)];
            RacFxQuote quote=new("quote-usd","source-demo","USD","BRL",5m,.02m,At.AddMinutes(-10),
                At.AddMinutes(-5),new string('A',64));
            return RacFxCashExposurePlanning.Evaluate(entries,[],[quote],"BRL",At,TimeSpan.FromHours(1));
        }
        Assert.False(Run("account-a",100m).TradingAuthorized);
        Assert.False(Run("account-a",100m).TransferAuthorized);
        RoundTrip(()=>Run("account-a",100m),()=>Run("account-a",120m),()=>Run("account-b",80m));
    }

    [Fact]
    public void Stage_20_30_archive_inventory_report_recovers_with_unrelated_category_unchanged()
    {
        RoundTrip(()=>Archive.Summarize([new("DEMO-A","SCIENTIFIC",120)]),
            ()=>Archive.Summarize([new("DEMO-A","SCIENTIFIC",125)]),
            ()=>Archive.Summarize([new("DEMO-B","HISTORICAL",80)]));
    }

    [Fact]
    public void Stage_21_30_notice_inventory_report_recovers_without_replacing_another_source()
    {
        var day=new DateOnly(2026,6,1);
        var first=new Notices.Notice("DEMO-SOURCE-A","DEMO-NOTICE-A",1,day.AddDays(-20),day.AddDays(-10),null);
        var other=new Notices.Notice("DEMO-SOURCE-B","DEMO-NOTICE-B",1,day.AddDays(-20),day.AddDays(-5),null);
        RoundTrip(()=>Notices.Inspect(day,[first]),
            ()=>Notices.Inspect(day,[first with{ReviewedOn=day.AddDays(-1)}]),
            ()=>Notices.Inspect(day,[other]));
    }
}
