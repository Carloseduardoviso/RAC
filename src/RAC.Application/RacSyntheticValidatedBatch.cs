using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static RAC.Application.RacSyntheticDataContractComparison;
using Quality=RAC.Application.RacSyntheticBatchQualityReconciliation;
using Registry=RAC.Application.RacSyntheticDataContractRegistry.Registry;

namespace RAC.Application;

/// <summary>Offline, metadata-bound reconciliation of validated fictional JSON records.
/// Identities, source roster, accepted lineage and receipts are explicit declarations.</summary>
public static class RacSyntheticValidatedBatch
{
    private const int MaxRows=1000;
    private const int MaxRecordBytes=64*1024;
    private const int MaxBatchBytes=4*1024*1024;
    private static readonly UTF8Encoding Utf8=new(false,true);
    public sealed record InputRow(string BatchId,string RowId,string LogicalKey,string Json);
    public sealed record Result(string Status,string ContractId,int Version,string RegistrySha256,int ExpectedSourceCount,
        int ValidRecordCount,int InvalidRecordCount,int? InputCount,int? RetainedCount,int? DuplicateCount,
        int? QuarantinedCount,IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool SourceAuthenticityVerified=>false;
        public bool DataQualityVerified=>false;
        public bool QuarantineExecuted=>false;
        public bool ExecutionAuthorized=>false;
    }
    private sealed record Inspection(bool Valid,string Digest,IReadOnlyList<string> Findings);
    private sealed record BoundRow(string RowId,string LogicalKey,bool Valid,string Digest,IReadOnlyList<string> Findings);
    private sealed record CanonicalField(string Name,FieldType Type,string? Value);

    /// <summary>Calculate identity for a valid, exact-version fictional declaration only;
    /// does not establish provenance or a receipt.</summary>
    public static string CanonicalPayloadDigest(Registry registry,string contractId,int version,string json)
    {
        CheckScope("SYNTHETIC_ONLY",registry,contractId,version);
        var inspection=Inspect(registry,contractId,version,EncodeRecord(json));
        if(!inspection.Valid)throw new ArgumentException("Invalid fictional record for the selected version.");
        return inspection.Digest;
    }

    public static Result Evaluate(string mode,Registry registry,string contractId,int version,Quality.Request request,
        IReadOnlyList<InputRow> input,IReadOnlyList<Quality.AcceptedRow> accepted,
        IReadOnlyList<Quality.QuarantineReceipt> quarantine)
    {
        CheckScope(mode,registry,contractId,version);
        ArgumentNullException.ThrowIfNull(request);
        if(!request.SyntheticMode||!Id(request.BatchId,"synthetic-batch-")||input is null||input.Count>MaxRows)
            throw new ArgumentException("Invalid fictional batch scope.");
        var rows=input.Take(MaxRows+1).ToArray();
        if(rows.Length!=input.Count||rows.Length>MaxRows)
            throw new ArgumentException("Declared fictional population changed.");
        var valid=new List<Quality.SourceRow>(rows.Length);
        var bound=new List<BoundRow>(rows.Length);
        var findings=new SortedSet<string>(StringComparer.Ordinal);
        var totalBytes=0;
        var contractExists=registry.Find(contractId,version) is not null;
        if(!contractExists)findings.Add("CONTRACT_NOT_FOUND");
        foreach(var row in rows)
        {
            if(row is null||row.BatchId!=request.BatchId||!Id(row.RowId,"synthetic-row-")||
                !Id(row.LogicalKey,"synthetic-key-"))
                throw new ArgumentException("Invalid or foreign fictional row metadata.");
            var bytes=EncodeRecord(row.Json);
            totalBytes+=bytes.Length;
            if(totalBytes>MaxBatchBytes)throw new ArgumentException("Fictional batch bytes exceed limit.");
            var result=Inspect(registry,contractId,version,bytes);
            bound.Add(new(row.RowId,row.LogicalKey,result.Valid,result.Digest,result.Findings));
            if(result.Valid)valid.Add(new(row.BatchId,row.RowId,row.LogicalKey,result.Digest));
            else
            {
                findings.Add("ROW_VALIDATION_FAILED");
                foreach(var code in result.Findings)findings.Add(code);
            }
        }
        // The original reconciliation validates the independent declared roster,
        // accepted lineage and receipts. Invalid records never enter this set,
        // and even a complete valid subset cannot qualify the entire batch.
        var quality=Quality.Evaluate(request,valid,accepted,quarantine);
        foreach(var finding in quality.Findings)findings.Add(finding);
        var complete=contractExists&&rows.Length==valid.Count&&quality.Status=="SYNTHETIC_BATCH_RECONCILIATION_ONLY";
        var digest=Digest(new
        {
            Schema="RAC_SYNTHETIC_VALIDATED_BATCH_V1",ContractId=contractId,Version=version,
            Registry=registry.EvidenceSha256,Reconciliation=quality.EvidenceSha256,
            Rows=bound.OrderBy(x=>x.RowId,StringComparer.Ordinal).ThenBy(x=>x.LogicalKey,StringComparer.Ordinal)
                .ThenBy(x=>x.Digest,StringComparer.Ordinal).ToArray()
        });
        return new(complete?"VALIDATED_SYNTHETIC_BATCH_ONLY":"INCOMPLETE_VALIDATED_SYNTHETIC_BATCH",
            contractId,version,registry.EvidenceSha256,quality.ExpectedSourceCount,valid.Count,rows.Length-valid.Count,
            complete?quality.InputCount:null,complete?quality.RetainedCount:null,
            complete?quality.DuplicateCount:null,complete?quality.QuarantinedCount:null,
            Array.AsReadOnly(findings.ToArray()),digest);
    }

    private static Inspection Inspect(Registry registry,string contractId,int version,byte[] bytes)
    {
        Inspection Invalid(params string[] codes)=>new(false,Convert.ToHexString(SHA256.HashData(bytes)),
            Array.AsReadOnly(codes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()));
        try
        {
            using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=16});
            var record=document.RootElement;
            var validation=RacSyntheticDataRecordValidation.Validate("SYNTHETIC_ONLY",registry,contractId,version,record);
            if(!validation.Valid)return Invalid(validation.Findings.Select(x=>x.Code).ToArray());
            var contract=registry.Find(contractId,version)!;
            var fields=contract.Fields.ToDictionary(x=>x.Name,StringComparer.Ordinal);
            var canonical=new List<CanonicalField>();
            foreach(var property in record.EnumerateObject().OrderBy(x=>x.Name,StringComparer.Ordinal))
            {
                var field=fields[property.Name];
                if(property.Value.ValueKind==JsonValueKind.Null)
                {
                    canonical.Add(new(field.Name,field.Type,null));
                    continue;
                }
                string value;
                switch(field.Type)
                {
                    case FieldType.Decimal:
                        var raw=property.Value.GetRawText();
                        if(raw.Length>128)return Invalid("DECIMAL_LITERAL_LIMIT");
                        value=ExactDecimal(raw);
                        break;
                    case FieldType.Integer:
                        value=property.Value.GetInt64().ToString(CultureInfo.InvariantCulture);
                        break;
                    case FieldType.Boolean:
                        value=property.Value.GetBoolean()?"true":"false";
                        break;
                    default:
                        value=property.Value.GetString()!;
                        break;
                }
                canonical.Add(new(field.Name,field.Type,value));
            }
            return new(true,Digest(new
            {
                Schema="RAC_SYNTHETIC_VALIDATED_PAYLOAD_V1",Contract=contract,Fields=canonical
            }),Array.Empty<string>());
        }
        catch(JsonException)
        {
            return Invalid("INVALID_JSON");
        }
    }

    // A valid decimal token can be rounded by GetDecimal. Normalize the
    // mathematical token exactly instead, so distinct declarations do not merge.
    private static string ExactDecimal(string raw)
    {
        var negative=raw.StartsWith("-",StringComparison.Ordinal);
        var unsigned=negative?raw[1..]:raw;
        var e=unsigned.IndexOfAny(['e','E']);
        var mantissa=e<0?unsigned:unsigned[..e];
        var exponent=e<0?BigInteger.Zero:BigInteger.Parse(unsigned[(e+1)..],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture);
        var dot=mantissa.IndexOf('.');
        if(dot>=0)exponent-=mantissa.Length-dot-1;
        var digits=mantissa.Replace(".","",StringComparison.Ordinal).TrimStart('0');
        if(digits.Length==0)return "0";
        var trimmed=digits.TrimEnd('0');
        exponent+=digits.Length-trimmed.Length;
        return (negative?"-":"")+trimmed+"e"+exponent.ToString(CultureInfo.InvariantCulture);
    }

    private static byte[] EncodeRecord(string json)
    {
        if(json is null||json.Length>MaxRecordBytes)throw new ArgumentException("Fictional record exceeds limit.");
        try
        {
            if(Utf8.GetByteCount(json)>MaxRecordBytes)throw new ArgumentException("Fictional record exceeds limit.");
            return Utf8.GetBytes(json);
        }
        catch(EncoderFallbackException){throw new ArgumentException("Invalid fictional record encoding.");}
    }

    private static void CheckScope(string mode,Registry registry,string contractId,int version)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if(mode!="SYNTHETIC_ONLY"||!Id(contractId,"demo-")||contractId.Contains('_')||version is <1 or >1_000_000)
            throw new ArgumentException("Invalid fictional contract scope.");
    }

    private static string Digest<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    private static bool Id(string? value,string prefix)=>value is {Length:<=80}&&value.Length>prefix.Length&&
        value.StartsWith(prefix,StringComparison.Ordinal)&&value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-' or '_');
}