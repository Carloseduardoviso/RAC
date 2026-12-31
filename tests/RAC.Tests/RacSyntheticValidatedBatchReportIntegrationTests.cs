using System.Security.Cryptography;
using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using static RAC.Application.RacSyntheticDataContractComparison;
using Quality=RAC.Application.RacSyntheticBatchQualityReconciliation;
using Batch=RAC.Application.RacSyntheticValidatedBatch;
using Source=RAC.Application.RacSyntheticBatchQualityReportSource;

namespace RAC.Tests;

public sealed class RacSyntheticValidatedBatchReportIntegrationTests
{
    private const string Contract="demo-batch-record";
    private const string BatchId="synthetic-batch-jan";
    private static readonly Window Jan=new(new(2028,1,1),new(2028,2,1));
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,16);
    private static readonly Field Count=new("demo-count",FieldType.Integer,false,true,null);
    private static readonly Field Note=new("demo-note",FieldType.Text,false,true,16);
    private static readonly RacSyntheticDataContractRegistry.Registry Registry=
        RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",[
            new(Contract,1,[Label,Count]),new(Contract,2,[Label,Count,Note])]);
    private static readonly Batch.InputRow[] Input=[
        new(BatchId,"synthetic-row-a1","synthetic-key-a","""{"demo-label":"alpha","demo-count":0}"""),
        new(BatchId,"synthetic-row-a2","synthetic-key-a","""{ "demo-count":0, "demo-label":"alpha" }"""),
        new(BatchId,"synthetic-row-b1","synthetic-key-b","""{"demo-label":"beta","demo-count":0}"""),
        new(BatchId,"synthetic-row-b2","synthetic-key-b","""{"demo-label":"beta"}""")];
    private static readonly Quality.Request Request=new(BatchId,
        ["synthetic-row-a1","synthetic-row-a2","synthetic-row-b1","synthetic-row-b2"],true);
    private static string Compute(string json,int version=1)=>Batch.CanonicalPayloadDigest(Registry,Contract,version,json);
    private static readonly Quality.AcceptedRow[] Accepted=[
        new(BatchId,"synthetic-key-a",Compute("""{"demo-label":"alpha","demo-count":0}"""),["synthetic-row-a1","synthetic-row-a2"])];
    private static readonly Quality.QuarantineReceipt[] Receipts=[
        new(BatchId,"synthetic-row-b1","synthetic-key-b",Compute("""{"demo-label":"beta","demo-count":0}""")),
        new(BatchId,"synthetic-row-b2","synthetic-key-b",Compute("""{"demo-label":"beta"}"""))];
    private static IReadOnlyList<RacSyntheticExecutiveReportReconciliation.SourceRow> Build(
        IReadOnlyList<Batch.InputRow> rows,IReadOnlyList<Quality.AcceptedRow> accepted,
        IReadOnlyList<Quality.QuarantineReceipt> receipts,int version=1)=>
        Source.Build("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",Jan,Registry,Contract,version,Request,rows,accepted,receipts);

    [Fact]
    public void Report_source_conserves_counts_from_validated_json_and_explicit_receipts()
    {
        var values=Build(Input,Accepted,Receipts).ToDictionary(x=>x.Metric.Name,x=>x.Value);
        Assert.Equal(4m,values["demo-batch-input-rows"]);
        Assert.Equal(1m,values["demo-batch-retained-rows"]);
        Assert.Equal(1m,values["demo-batch-duplicate-rows"]);
        Assert.Equal(2m,values["demo-batch-quarantine-receipts"]);
    }

    [Fact]
    public void Invalid_json_or_wrong_receipt_digest_preserves_unknown_totals_and_blocks_export()
    {
        var invalid=Input.ToArray();
        invalid[0]=invalid[0] with{Json="""{"demo-count":0}"""};
        foreach(var rows in new[]{Build(invalid,Accepted,Receipts),
            Build(Input,Accepted,[Receipts[0],Receipts[1] with{PayloadSha256=new string('A',64)}])})
        {
            Assert.Equal(4m,rows.Single(x=>x.Metric.Name=="demo-batch-expected-rows").Value);
            Assert.All(rows.Where(x=>x.Metric.Name!="demo-batch-expected-rows"),x=>Assert.Null(x.Value));
            var request=new RacSyntheticExecutiveReportSeries.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",
                Cadence.Monthly,new(2028,2,15),1,Source.Metrics);
            var review=rows.Select(x=>x with{Value=x.Value??0m,EvidenceSha256=new string('B',64)}).ToArray();
            var result=RacSyntheticExecutiveReportReconciliation.Build(request,rows,review);
            Assert.Null(result.Package.Zip);
            Assert.Empty(result.Accepted);
        }
    }

    [Fact]
    public void Version_exactness_cannot_fall_back_or_reuse_prior_version_receipts()
    {
        var unknown=Build(Input,Accepted,Receipts,3);
        Assert.All(unknown.Where(x=>x.Metric.Name!="demo-batch-expected-rows"),x=>Assert.Null(x.Value));
        var wrongVersion=Build(Input,Accepted,Receipts,2);
        Assert.All(wrongVersion.Where(x=>x.Metric.Name!="demo-batch-expected-rows"),x=>Assert.Null(x.Value));
        var version2Accepted=Accepted.Select(x=>x with{PayloadSha256=Compute("""{"demo-label":"alpha","demo-count":0}""",2)}).ToArray();
        var version2Receipts=new[]{
            Receipts[0] with{PayloadSha256=Compute("""{"demo-label":"beta","demo-count":0}""",2)},
            Receipts[1] with{PayloadSha256=Compute("""{"demo-label":"beta"}""",2)}};
        var correct=Build(Input,version2Accepted,version2Receipts,2);
        Assert.Equal(4m,correct.Single(x=>x.Metric.Name=="demo-batch-input-rows").Value);
        Assert.NotEqual(Build(Input,Accepted,Receipts)[0].EvidenceSha256,correct[0].EvidenceSha256);
    }

    [Fact]
    public void Report_source_rejects_nonfictional_mode()
    {
        Assert.Throws<ArgumentException>(()=>Source.Build("LIVE","PAPER_DEMO","demo-executive",Jan,
            Registry,Contract,1,Request,Input,Accepted,Receipts));
    }

    [Fact]
    public void Existing_demo_preview_evidence_matches_validated_source_and_separate_declared_review()
    {
        var primary=Build(Input,Accepted,Receipts);
        decimal[] declared=[4m,4m,1m,1m,2m];
        var review=Source.Metrics.Select((metric,index)=>{
            var value=declared[index];
            var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
                {Fixture="demo-batch-review",Window=Jan,Metric=metric,Total=value})));
            return new RacSyntheticExecutiveReportReconciliation.SourceRow("PAPER_DEMO","demo-executive",Jan,metric,value,digest);
        }).ToArray();
        var request=new RacSyntheticExecutiveReportSeries.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",
            Cadence.Monthly,new(2028,2,15),1,Source.Metrics);
        var expected=RacSyntheticExecutiveReportReconciliation.Build(request,primary,review);
        Assert.NotNull(expected.Package.Zip);
        var preview=RacSyntheticExecutiveReportDemo.Preview(new(Cadence.Monthly,2,[Category.Operations]));
        Assert.NotNull(preview.Package.Zip);
        var actual=preview.Metrics.Where(m=>m.Period==Jan&&m.Name.StartsWith("demo-batch-",StringComparison.Ordinal))
            .OrderBy(x=>x.Name,StringComparer.Ordinal).ToArray();
        Assert.Equal(5,actual.Length);
        Assert.Equal(expected.Accepted.OrderBy(x=>x.Metric.Name,StringComparer.Ordinal).Select(x=>x.EvidenceSha256),
            actual.Select(x=>x.EvidenceSha256));
        Assert.False(preview.Package.RealDataVerified);
        Assert.False(preview.ReportDelivered);
    }
}