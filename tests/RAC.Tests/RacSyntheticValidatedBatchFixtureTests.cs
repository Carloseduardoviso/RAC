using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticDataContractComparison;
using Quality=RAC.Application.RacSyntheticBatchQualityReconciliation;
using Batch=RAC.Application.RacSyntheticValidatedBatch;
using Source=RAC.Application.RacSyntheticBatchQualityReportSource;

namespace RAC.Tests;

public sealed class RacSyntheticValidatedBatchFixtureTests
{
    private const string BatchId="synthetic-batch-demo";
    private const string ContractId="demo-record";
    private static readonly Window Jan=new(new(2028,1,1),new(2028,2,1));
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,16);
    private static readonly Field Count=new("demo-count",FieldType.Integer,false,true,null);
    private static readonly Field Note=new("demo-note",FieldType.Text,false,true,16);
    private static readonly RacSyntheticDataContractRegistry.Registry Registry=
        RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",[
            new(ContractId,1,[Label,Count]),new(ContractId,2,[Label,Count,Note])]);
    private static readonly Batch.InputRow A=new(BatchId,"synthetic-row-a1","synthetic-key-a",
        """{"demo-label":"a","demo-count":0}""");
    private static readonly Batch.InputRow B=new(BatchId,"synthetic-row-a2","synthetic-key-a",
        """{"demo-label":"a"}""");
    private static readonly Quality.Request Request=new(BatchId,["synthetic-row-a1","synthetic-row-a2"],true);
    private static readonly Quality.QuarantineReceipt[] Receipts=[
        new(BatchId,A.RowId,A.LogicalKey,Batch.CanonicalPayloadDigest(Registry,ContractId,1,"""{"demo-label":"a","demo-count":0}""")),
        new(BatchId,B.RowId,B.LogicalKey,Batch.CanonicalPayloadDigest(Registry,ContractId,1,"""{"demo-label":"a"}"""))];

    private static byte[] Fixture(Batch.InputRow[]? input=null,Quality.QuarantineReceipt[]? receipts=null,
        int version=1,string mode="SYNTHETIC_ONLY",string? digest=null)=>JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_VALIDATED_BATCH_FIXTURE_V1",Mode=mode,Environment="PAPER_DEMO",
            Portfolio="demo-executive",Window=Jan,RegistrySha256=digest??Registry.EvidenceSha256,Registry.Contracts,
            ContractId,Version=version,Request,Input=input??[A,B],Accepted=Array.Empty<Quality.AcceptedRow>(),
            Quarantine=receipts??Receipts
        });

    private static Source.FixtureResult Read(byte[] bytes)
    {
        using var stream=new MemoryStream(bytes);
        return Source.BuildFromFixture(stream);
    }

    private static RacSyntheticExecutiveReportReconciliation.Result Reconcile(Source.FixtureResult fixture, decimal[] expected)
    {
        var request=new RacSyntheticExecutiveReportSeries.Request("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",
            Cadence.Monthly,new(2028,2,15),1,Source.Metrics);
        var review=Source.Metrics.Select((metric,i)=>new RacSyntheticExecutiveReportReconciliation.SourceRow(
            "PAPER_DEMO","demo-executive",Jan,metric,expected[i],new string('D',64))).ToArray();
        return RacSyntheticExecutiveReportReconciliation.Build(request,fixture.Metrics,review);
    }

    [Fact]
    public void Explicitly_selected_fixture_file_yields_aggregate_and_actual_csv_preserving_known_zero()
    {
        var directory=Path.Combine(Path.GetTempPath(),"RAC_VALIDATED_BATCH_TEST_"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path=Path.Combine(directory,"batch.json");
            var bytes=Fixture();
            File.WriteAllBytes(path,bytes);
            Source.FixtureResult result;
            using(var file=File.OpenRead(path))
            {
                result=Source.BuildFromFixture(file);
                Assert.True(file.CanRead);
                Assert.Equal(file.Length,file.Position);
            }
            Assert.Equal(bytes,File.ReadAllBytes(path));
            Assert.Equal("VALIDATED_SYNTHETIC_BATCH_ONLY",result.Batch.Status);
            Assert.Equal(0,result.Batch.RetainedCount);
            Assert.False(result.Batch.QuarantineExecuted);
            var reconciliation=Reconcile(result,[2m,2m,0m,0m,2m]);
            Assert.NotNull(reconciliation.Package.Zip);
            using var zip=new ZipArchive(new MemoryStream(reconciliation.Package.Zip),ZipArchiveMode.Read);
            using var reader=new StreamReader(zip.GetEntry("executive-series-demo.csv")!.Open());
            var rows=reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x=>x.Split(',')).ToArray();
            Assert.Equal(5,rows.Length);
            Assert.Contains(rows,r=>r[5]=="demo-batch-retained-rows"&&r[7]=="0");
            Assert.Contains(rows,r=>r[5]=="demo-batch-quarantine-receipts"&&r[7]=="2");
            Assert.False(reconciliation.Package.RealDataVerified);
        }
        finally { Directory.Delete(directory,true); }
    }

    [Fact]
    public void Incomplete_receipts_invalid_json_and_wrong_version_stay_unknown_and_block_export()
    {
        foreach(var bytes in new[]{
            Fixture(receipts:[Receipts[0]]),
            Fixture(input:[A with{Json="""{"demo-count":0}"""},B]),
            Fixture(version:3),
            Fixture(version:2)})
        {
            var report=Read(bytes);
            Assert.Equal("INCOMPLETE_VALIDATED_SYNTHETIC_BATCH",report.Batch.Status);
            Assert.Equal(2,report.Batch.ExpectedSourceCount);
            Assert.Null(report.Batch.InputCount);
            Assert.All(report.Metrics.Where(x=>x.Metric.Name!="demo-batch-expected-rows"),x=>Assert.Null(x.Value));
            Assert.Null(Reconcile(report,[2m,0m,0m,0m,0m]).Package.Zip);
        }
    }

    [Fact]
    public void Fixture_path_matches_in_memory_validated_source_exactly_without_payload_projection()
    {
        var report=Read(Fixture());
        var rows=Source.Build("SYNTHETIC_ONLY","PAPER_DEMO","demo-executive",Jan,Registry,ContractId,1,
            Request,[A,B],[],Receipts);
        Assert.Equal(rows,report.Metrics);
        var output=JsonSerializer.Serialize(report);
        Assert.DoesNotContain(A.Json,output);
        Assert.DoesNotContain(A.RowId,output);
        Assert.DoesNotContain(A.LogicalKey,output);
        Assert.DoesNotContain(Receipts[0].PayloadSha256,output);
    }

    [Fact]
    public void Schema_requires_exact_member_names_presence_and_no_duplicates()
    {
        var bytes=Fixture();
        JsonObject Root()=>JsonNode.Parse(bytes)!.AsObject();
        void Reject(JsonObject value)=>Assert.Throws<InvalidDataException>(()=>Read(JsonSerializer.SerializeToUtf8Bytes(value)));
        var missing=Root();missing.Remove("Version");Reject(missing);
        var unknown=Root();unknown["Unexpected"]=true;Reject(unknown);
        var wrong=Root();wrong["Schema"]="RAC_SYNTHETIC_VALIDATED_BATCH_FIXTURE_V2";Reject(wrong);
        var nested=Root();nested["Request"]!.AsObject()["Unexpected"]=true;Reject(nested);
        var nestedMissing=Root();nestedMissing["Request"]!.AsObject().Remove("SyntheticMode");Reject(nestedMissing);
        var json=System.Text.Encoding.UTF8.GetString(bytes);
        var duplicate=json.Replace("\"Version\":1,\"Request\"","\"Version\":1,\"Version\":1,\"Request\"",StringComparison.Ordinal);
        Assert.NotEqual(json,duplicate);
        Assert.Throws<InvalidDataException>(()=>Read(System.Text.Encoding.UTF8.GetBytes(duplicate)));
    }

    [Fact]
    public void Aggregate_json_export_keeps_known_zero_and_excludes_input_identifiers()
    {
        using var input=new MemoryStream(Fixture());
        using var output=new MemoryStream();
        Assert.True(RacSyntheticBatchQualityProjection.ExportJson(input,output));
        Assert.True(input.CanRead);
        Assert.True(output.CanWrite);
        var text=System.Text.Encoding.UTF8.GetString(output.ToArray());
        using var document=JsonDocument.Parse(text);
        var root=document.RootElement;
        Assert.Equal(1,root.GetProperty("SchemaVersion").GetInt32());
        Assert.Equal("SYNTHETIC_BATCH_QUALITY_PROJECTION",root.GetProperty("DocumentType").GetString());
        Assert.Equal("SYNTHETIC_ONLY",root.GetProperty("Scope").GetString());
        Assert.Equal("VALIDATED_SYNTHETIC_BATCH_ONLY",root.GetProperty("Status").GetString());
        var metrics=root.GetProperty("Metrics").EnumerateArray().ToArray();
        Assert.Equal(5,metrics.Length);
        Assert.Equal(new decimal[]{2,2,0,0,2},metrics.Select(x=>x.GetProperty("Value").GetDecimal()).ToArray());
        Assert.All(metrics,x=>
        {
            Assert.Equal("Operations",x.GetProperty("Category").GetString());
            Assert.Equal("COUNT",x.GetProperty("Unit").GetString());
            Assert.Equal("PAPER_DEMO",x.GetProperty("Environment").GetString());
            Assert.Equal(64,x.GetProperty("EvidenceSha256").GetString()!.Length);
        });
        Assert.Equal("demo-batch-retained-rows",metrics[2].GetProperty("Name").GetString());
        Assert.Equal("demo-batch-quarantine-receipts",metrics[4].GetProperty("Name").GetString());
        foreach(var flag in new[]{"SourceAuthenticityVerified","DataQualityVerified","QuarantineExecuted","ExecutionAuthorized"})
            Assert.False(root.GetProperty(flag).GetBoolean());
        foreach(var privateValue in new[]{A.RowId,A.LogicalKey,Receipts[0].PayloadSha256,A.Json,BatchId})
            Assert.DoesNotContain(privateValue,text,StringComparison.Ordinal);
        Assert.DoesNotContain("\"Input\"",text,StringComparison.Ordinal);
        Assert.DoesNotContain("\"Contracts\"",text,StringComparison.Ordinal);
    }

    [Fact]
    public void Incomplete_aggregate_export_preserves_unknown_without_claiming_completion()
    {
        using var input=new MemoryStream(Fixture(receipts:[Receipts[0]]));
        using var output=new MemoryStream();
        Assert.False(RacSyntheticBatchQualityProjection.ExportJson(input,output));
        using var document=JsonDocument.Parse(output.ToArray());
        var root=document.RootElement;
        Assert.Equal("INCOMPLETE_VALIDATED_SYNTHETIC_BATCH",root.GetProperty("Status").GetString());
        Assert.False(root.GetProperty("ExecutionAuthorized").GetBoolean());
        var metrics=root.GetProperty("Metrics").EnumerateArray().ToArray();
        Assert.Equal(5,metrics.Length);
        Assert.Equal(2m,metrics[0].GetProperty("Value").GetDecimal());
        Assert.All(metrics.Skip(1),x=>Assert.Equal(JsonValueKind.Null,x.GetProperty("Value").ValueKind));
    }

    [Fact]
    public void Invalid_fixture_does_not_emit_partial_output_and_existing_destination_is_rejected()
    {
        using var invalid=new MemoryStream(Fixture(mode:"LIVE"));
        using var output=new MemoryStream();
        Assert.Throws<InvalidDataException>(()=>RacSyntheticBatchQualityProjection.ExportJson(invalid,output));
        Assert.Equal(0,output.Length);
        using var valid=new MemoryStream(Fixture());
        output.WriteByte(42);
        Assert.Throws<ArgumentException>(()=>RacSyntheticBatchQualityProjection.ExportJson(valid,output));
        Assert.Equal(new byte[]{42},output.ToArray());
        Assert.Equal(0,valid.Position);
    }

    [Fact]
    public void Committed_cli_fixture_produces_the_same_passive_aggregate_contract()
    {
        DirectoryInfo? root=new(AppContext.BaseDirectory);
        while(root is not null&&!File.Exists(Path.Combine(root.FullName,"RAC.slnx")))root=root.Parent;
        Assert.NotNull(root);
        var path=Path.Combine(root.FullName,"docs","fixtures","synthetic-batch-quality-fixture-v1.json");
        var before=File.ReadAllBytes(path);
        using(var input=File.OpenRead(path))
        using(var output=new MemoryStream())
        {
            Assert.True(RacSyntheticBatchQualityProjection.ExportJson(input,output));
            using var document=JsonDocument.Parse(output.ToArray());
            Assert.Equal(new decimal[]{1,1,1,0,0},document.RootElement.GetProperty("Metrics").EnumerateArray()
                .Select(x=>x.GetProperty("Value").GetDecimal()).ToArray());
        }
        Assert.Equal(before,File.ReadAllBytes(path));
    }

    [Fact]
    public void Registry_digest_mode_and_file_size_are_strict()
    {
        Assert.Throws<InvalidDataException>(()=>Read(Fixture(digest:new string('A',64))));
        Assert.Throws<InvalidDataException>(()=>Read(Fixture(mode:"LIVE")));
        var altered=JsonNode.Parse(Fixture())!.AsObject();
        altered["Contracts"]!.AsArray()[0]!.AsObject()["Fields"]!.AsArray()[1]!.AsObject()["MaxLength"]=12;
        Assert.Throws<InvalidDataException>(()=>Read(JsonSerializer.SerializeToUtf8Bytes(altered)));
        Assert.Throws<InvalidDataException>(()=>Read(new byte[8*1024*1024+1]));
    }
}