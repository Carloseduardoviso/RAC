using System.Globalization;
using System.Text.Json;
using static RAC.Application.RacSyntheticDataContractComparison;
using Registry = RAC.Application.RacSyntheticDataContractRegistry.Registry;

namespace RAC.Application;

/// <summary>Read-only validation of ordinary fictional JSON records against an exact,
/// previously declared registry version. No coercion, schema activation or runtime access.</summary>
public static class RacSyntheticDataRecordValidation
{
    public sealed record Finding(string FieldName,string Code);
    public sealed record Result(bool Valid,string ContractId,int Version,string RegistrySha256,IReadOnlyList<Finding> Findings)
    {
        public bool RuntimeChanged=>false;
        public bool DeploymentAuthorized=>false;
        public bool RuntimeCompatibilityVerified=>false;
    }

    public static Result Validate(string mode,Registry registry,string id,int version,JsonElement record)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if(mode!="SYNTHETIC_ONLY")throw new ArgumentException("Fictional records only.");
        var findings=new List<Finding>();
        var contract=registry.Find(id,version);
        if(contract is null)
        {
            findings.Add(new("","CONTRACT_NOT_FOUND"));
            return Finish();
        }
        if(record.ValueKind!=JsonValueKind.Object)
        {
            findings.Add(new("","OBJECT_EXPECTED"));
            return Finish();
        }

        var declared=contract.Fields.ToDictionary(x=>x.Name,StringComparer.Ordinal);
        var observed=new HashSet<string>(StringComparer.Ordinal);
        foreach(var property in record.EnumerateObject())
        {
            if(!observed.Add(property.Name))
            {
                findings.Add(new(property.Name,"DUPLICATE_FIELD"));
                continue;
            }
            if(!declared.TryGetValue(property.Name,out var field))
            {
                findings.Add(new(property.Name,"UNKNOWN_FIELD"));
                continue;
            }
            var value=property.Value;
            if(value.ValueKind==JsonValueKind.Null)
            {
                if(!field.Nullable)findings.Add(new(field.Name,"NULL_NOT_ALLOWED"));
                continue;
            }
            bool matches=field.Type switch
            {
                FieldType.Text=>value.ValueKind==JsonValueKind.String,
                FieldType.Integer=>value.ValueKind==JsonValueKind.Number&&value.TryGetInt64(out _),
                FieldType.Decimal=>value.ValueKind==JsonValueKind.Number&&value.TryGetDecimal(out _),
                FieldType.Boolean=>value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                FieldType.Date=>value.ValueKind==JsonValueKind.String&&DateOnly.TryParseExact(value.GetString(),
                    "yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _),
                _=>false
            };
            if(!matches)findings.Add(new(field.Name,"TYPE_MISMATCH"));
            else if(field.Type==FieldType.Text&&field.MaxLength is int limit&&value.GetString()!.Length>limit)
                findings.Add(new(field.Name,"TEXT_LIMIT"));
        }
        foreach(var field in contract.Fields.Where(x=>x.Required&&!observed.Contains(x.Name)))
            findings.Add(new(field.Name,"MISSING_REQUIRED"));
        return Finish();

        Result Finish()=>new(findings.Count==0,id,version,registry.EvidenceSha256,
            Array.AsReadOnly(findings.OrderBy(x=>x.FieldName,StringComparer.Ordinal)
                .ThenBy(x=>x.Code,StringComparer.Ordinal).ToArray()));
    }
}
