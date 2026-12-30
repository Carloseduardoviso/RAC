using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using RAC.Application;
using Csv=RAC.Application.RacSyntheticExecutiveReport;
using Proposal=RAC.Application.RacSyntheticProposalReview;
using Department=RAC.Application.RacSyntheticDepartmentPlanReview;
using History=RAC.Application.RacSyntheticHistoricalGroupSummary;
using Labels=RAC.Application.RacSyntheticStrategyHistorySummary;

namespace RAC.Tests;

public sealed class RacSyntheticCorporateResearchReportTests
{
    private static readonly DateOnly Start=new(2026,12,1),End=new(2026,12,31);
    private static readonly RacExecutiveReportPeriods.Window Period=new(Start,End.AddDays(1));
    private static string Digest(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
    private static string Hash<T>(T item)=>Digest(JsonSerializer.SerializeToUtf8Bytes(item));

    private static (Csv.Request Plan,Csv.Observation[] Rows) Corporate(long cost)
    {
        var draft=new Proposal.Proposal("demo-a",cost,1500,Proposal.RiskLabel.Low,"demo-protocol",0.1m,
            [new("demo-observation-a",10m),new("demo-observation-b",10.1m)]);
        var p=Proposal.Review("SYNTHETIC_ONLY",[draft]);
        var d=Department.Compare("SYNTHETIC_ONLY",Start,End,End,[new("demo-dept",10000,9000+cost,5,4)]);
        Assert.False(p.DecisionAuthorized);Assert.False(d.BudgetChangeAuthorized);
        var keys=new Csv.MetricKey[]{new(Csv.Category.Learning,"demo-proposals","COUNT"),
            new(Csv.Category.Costs,"demo-cost","BRL")};
        var plan=new Csv.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-corporate",Period,keys);
        return(plan,[new("PAPER_DEMO",plan.Portfolio,Period,keys[0],p.Rows.Count,true,p.EvidenceSha256),
            new("PAPER_DEMO",plan.Portfolio,Period,keys[1],d.Total.DeclaredCostCents/100m,true,d.EvidenceSha256)]);
    }

    private static (Csv.Request Plan,Csv.Observation[] Rows) Research(long costs)
    {
        var samples=Enumerable.Range(0,5).Select(i=>new History.Sample(End.AddDays(i-4),i*.01m)).ToArray();
        var h=History.Summarize("SYNTHETIC_ONLY",End,
            [new("demo-research",1,"demo-partition","BRL",1000,500,costs,samples)]);
        var labels=Labels.Summarize([new("DEMO-A",1,Start,"RESEARCH",null)]);
        Assert.False(h.OptimizationPerformed);Assert.False(labels.TradingAuthorized);
        var keys=new Csv.MetricKey[]{new(Csv.Category.Costs,"demo-declared-cost","BRL"),
            new(Csv.Category.Strategies,"demo-historical-labels","COUNT")};
        var plan=new Csv.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-research",Period,keys);
        return(plan,[new("PAPER_DEMO",plan.Portfolio,Period,keys[0],h.DeclaredCostsMinor/100m,true,h.EvidenceSha256),
            new("PAPER_DEMO",plan.Portfolio,Period,keys[1],labels.EntryCount,true,Hash(labels))]);
    }

    private static Csv.Report Check((Csv.Request Plan,Csv.Observation[] Rows) input)
    {
        var r=Csv.Build(input.Plan,input.Rows);
        Assert.Equal("DECLARED_REPORT_ONLY",r.Status);
        Assert.NotNull(r.Csv);
        Assert.All(input.Rows,row=>Assert.Contains(row.EvidenceSha256,r.Csv));
        Assert.Null(Csv.Build(input.Plan,[input.Rows[0]]).Csv);
        Assert.False(r.TradingAuthorized);Assert.False(r.RealDataVerified);Assert.False(r.ReportDelivered);
        return r;
    }

    [Fact]
    public void Stage_22_29_proposal_and_department_declarations_generate_consultative_report()
    {
        var input=Corporate(1000);
        var r=Check(input);
        Assert.Contains("demo-proposals",r.Csv);
        Assert.Contains("demo-cost,BRL,100,",r.Csv);
    }

    [Fact]
    public void Stage_23_29_historical_cost_and_label_declarations_generate_consultative_report()
    {
        var r=Check(Research(40));
        Assert.Contains("demo-declared-cost",r.Csv);
        Assert.Contains("demo-historical-labels",r.Csv);
    }

    private static void Restore(Func<Csv.Report> baseline,Func<Csv.Report> candidate,Func<Csv.Report> independent)
    {
        var dir=Path.Combine(Path.GetTempPath(),"rac-csv-recovery-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file=Path.Combine(dir,"report.csv");var backup=Path.Combine(dir,"baseline.csv");
            var neighbor=Path.Combine(dir,"independent.csv");
            byte[] Bytes(Csv.Report r)=>Encoding.UTF8.GetBytes(r.Csv!);
            var original=Bytes(baseline());var separate=Bytes(independent());
            File.WriteAllBytes(file,original);File.WriteAllBytes(neighbor,separate);
            File.Copy(file,backup);
            File.WriteAllBytes(file,Bytes(candidate()));
            Assert.NotEqual(Digest(original),Digest(File.ReadAllBytes(file)));
            File.Copy(backup,file,true);
            Assert.Equal(original,File.ReadAllBytes(file));
            Assert.Equal(original,Bytes(baseline()));
            Assert.Equal(separate,File.ReadAllBytes(neighbor));
        }
        finally {Directory.Delete(dir,true);}
    }

    [Fact]
    public void Stage_22_30_corporate_csv_can_be_restored_without_touching_research_report()
        =>Restore(()=>Check(Corporate(1000)),()=>Check(Corporate(1100)),()=>Check(Research(40)));

    [Fact]
    public void Stage_23_30_research_csv_can_be_restored_without_touching_corporate_report()
        =>Restore(()=>Check(Research(40)),()=>Check(Research(50)),()=>Check(Corporate(1000)));
}
