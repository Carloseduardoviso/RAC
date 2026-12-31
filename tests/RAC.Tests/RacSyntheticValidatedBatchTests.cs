using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacSyntheticDataContractComparison;
using Batch=RAC.Application.RacSyntheticValidatedBatch;
using Quality=RAC.Application.RacSyntheticBatchQualityReconciliation;

namespace RAC.Tests;

public sealed class RacSyntheticValidatedBatchTests
{
    private const string BatchId="synthetic-batch-demo";
    private const string ContractId="demo-record";
    private static readonly Field Label=new("demo-label",FieldType.Text,true,false,16);
    private static readonly Field Count=new("demo-count",FieldType.Integer,false,true,null);
    private static readonly Field Value=new("demo-value",FieldType.Decimal,false,true,null);
    private static readonly Field Date=new("demo-date",FieldType.Date,false,true,null);
    private static readonly RacSyntheticDataContractRegistry.Registry Registry=
        RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",[
            new(ContractId,1,[Label,Count,Value]),new(ContractId,2,[Label,Count,Value,Date])]);
    private static string Hash(string json,int version=1)=>
        Batch.CanonicalPayloadDigest(Registry,ContractId,version,json);
    private static readonly Batch.InputRow A=new(BatchId,"synthetic-row-a1","synthetic-key-a",
        """{"demo-label":"a","demo-value":1.00}""");
    private static readonly Batch.InputRow Duplicate=new(BatchId,"synthetic-row-a2","synthetic-key-a",
        """{ "demo-value":1e0, "demo-label":"a" }""");
    private static readonly Batch.InputRow Conflict1=new(BatchId,"synthetic-row-b1","synthetic-key-b",
        """{"demo-label":"b","demo-count":0}""");
    private static readonly Batch.InputRow Conflict2=new(BatchId,"synthetic-row-b2","synthetic-key-b",
        """{"demo-label":"b"}""");
    private static Quality.Request Request(params Batch.InputRow[] rows)=>new(BatchId,rows.Select(x=>x.RowId).ToArray(),true);
    private static Quality.AcceptedRow Accepted(params Batch.InputRow[] rows)=>
        new(BatchId,rows[0].LogicalKey,Hash(rows[0].Json),rows.Select(x=>x.RowId).ToArray());
    private static Quality.QuarantineReceipt Receipt(Batch.InputRow row)=>new(BatchId,row.RowId,row.LogicalKey,Hash(row.Json));
    private static Batch.Result Run(Quality.Request request,Batch.InputRow[] input,
        Quality.AcceptedRow[] accepted,Quality.QuarantineReceipt[] receipts,int version=1)=>
        Batch.Evaluate("SYNTHETIC_ONLY",Registry,ContractId,version,request,input,accepted,receipts);

    [Fact]
    public void Valid_fields_canonicalize_and_explicit_dispositions_conserve_all_rows()
    {
        Assert.Equal(Hash(A.Json),Hash(Duplicate.Json));
        Assert.NotEqual(Hash(Conflict1.Json),Hash(Conflict2.Json));
        var input=new[]{A,Duplicate,Conflict1,Conflict2};
        var r=Run(Request(input),input,[Accepted(A,Duplicate)],[Receipt(Conflict1),Receipt(Conflict2)]);
        Assert.Equal("VALIDATED_SYNTHETIC_BATCH_ONLY",r.Status);
        Assert.Equal(4,r.ExpectedSourceCount);
        Assert.Equal(4,r.ValidRecordCount);
        Assert.Equal(0,r.InvalidRecordCount);
        Assert.Equal(4,r.InputCount);
        Assert.Equal(1,r.RetainedCount);
        Assert.Equal(1,r.DuplicateCount);
        Assert.Equal(2,r.QuarantinedCount);
        Assert.Empty(r.Findings);
        Assert.False(r.SourceAuthenticityVerified);
        Assert.False(r.DataQualityVerified);
        Assert.False(r.QuarantineExecuted);
    }

    [Fact]
    public void Digest_preserves_exact_decimal_identity_and_absent_null_and_zero()
    {
        Assert.NotEqual(Hash("""{"demo-label":"x"}"""),Hash("""{"demo-label":"x","demo-count":null}"""));
        Assert.NotEqual(Hash("""{"demo-label":"x","demo-count":null}"""),Hash("""{"demo-label":"x","demo-count":0}"""));
        Assert.Equal(Hash("""{"demo-label":"x","demo-value":12.7500}"""),Hash("""{"demo-value":1275e-2,"demo-label":"x"}"""));
        Assert.NotEqual(Hash("""{"demo-label":"x","demo-value":1}"""),Hash("""{"demo-label":"x","demo-value":1.00000000000000000000000000001}"""));
    }

    [Fact]
    public void Invalid_rows_cannot_be_dropped_to_claim_complete_reconciliation()
    {
        var invalid=A with{RowId="synthetic-row-invalid",Json="""{"demo-count":0}"""};
        var malformed=invalid with{RowId="synthetic-row-malformed",Json="{"};
        var r=Run(Request(A),[A,invalid,malformed],[Accepted(A)],[]);
        Assert.Equal("INCOMPLETE_VALIDATED_SYNTHETIC_BATCH",r.Status);
        Assert.Equal(1,r.ValidRecordCount);
        Assert.Equal(2,r.InvalidRecordCount);
        Assert.Null(r.InputCount);
        Assert.Null(r.RetainedCount);
        Assert.Null(r.DuplicateCount);
        Assert.Null(r.QuarantinedCount);
        Assert.Contains("ROW_VALIDATION_FAILED",r.Findings);
        Assert.Contains("INVALID_JSON",r.Findings);
    }

    [Fact]
    public void Missing_or_incorrect_receipts_and_missing_roster_block_all_quality_totals()
    {
        var input=new[]{Conflict1,Conflict2};
        var missing=Run(Request(input),input,[],[Receipt(Conflict1)]);
        Assert.Null(missing.QuarantinedCount);
        Assert.Contains("QUARANTINE_SCOPE_MISMATCH",missing.Findings);
        Assert.Null(Run(Request(input),[Conflict1],[],[]).InputCount);
        var rejected=Run(Request(input),input,[Accepted(Conflict1)],[Receipt(Conflict2)]);
        Assert.Null(rejected.RetainedCount);
        Assert.Contains("ACCEPTED_SCOPE_MISMATCH",rejected.Findings);
    }

    [Fact]
    public void Exact_historical_version_is_bound_without_latest_fallback()
    {
        Assert.NotEqual(Hash(A.Json,1),Hash(A.Json,2));
        var historical=A with {Json="""{"demo-label":"sample","demo-date":"2028-02-29"}"""};
        var invalid=Run(Request(historical),[historical],[],[],1);
        Assert.Equal(1,invalid.InvalidRecordCount);
        Assert.Null(invalid.InputCount);
        var valid=Run(Request(historical),[historical],
            [new(BatchId,historical.LogicalKey,Hash(historical.Json,2),[historical.RowId])],[],2);
        Assert.Equal(1,valid.InputCount);
        Assert.Equal(2,valid.Version);
        var unknown=Run(Request(A),[A],[],[],3);
        Assert.Null(unknown.InputCount);
        Assert.Contains("CONTRACT_NOT_FOUND",unknown.Findings);
    }

    [Fact]
    public void Evidence_is_canonical_and_aggregate_without_exposing_payload()
    {
        var input=new[]{A,Duplicate,Conflict1,Conflict2};
        var original=Run(Request(input),input,[Accepted(A,Duplicate)],[Receipt(Conflict1),Receipt(Conflict2)]);
        var reordered=Run(Request(input.Reverse().ToArray()),input.Reverse().ToArray(),
            [Accepted(Duplicate,A)],[Receipt(Conflict2),Receipt(Conflict1)]);
        Assert.Equal(original.EvidenceSha256,reordered.EvidenceSha256);
        Assert.Equal(64,original.EvidenceSha256.Length);
        Assert.NotEqual(original.EvidenceSha256,Run(Request(input),input,[Accepted(A,Duplicate)],[Receipt(Conflict1)]).EvidenceSha256);
        var json=JsonSerializer.Serialize(original);
        Assert.DoesNotContain(A.Json,json);
        Assert.DoesNotContain(A.LogicalKey,json);
        Assert.DoesNotContain(A.RowId,json);
        Assert.DoesNotContain(Hash(A.Json),json);
    }

    [Fact]
    public void Scope_and_payload_bounds_reject_foreign_or_unbounded_inputs()
    {
        Assert.Throws<ArgumentException>(()=>Batch.Evaluate("LIVE",Registry,ContractId,1,Request(A),[A],[],[]));
        Assert.Throws<ArgumentException>(()=>Run(Request(A),[A with{BatchId="synthetic-batch-other"}],[],[]));
        Assert.Throws<ArgumentException>(()=>Run(Request(A),[A with{RowId="real-row"}],[],[]));
        Assert.Throws<ArgumentException>(()=>Run(Request(A),[A with{Json=new string('x',65537)}],[],[]));
        Assert.Throws<ArgumentException>(()=>Hash("""{"demo-label":"x","demo-label":"x"}"""));
    }
}