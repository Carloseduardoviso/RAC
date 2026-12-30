using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Compares flat fictional field declarations for backward compatibility:
/// can a closed new reader accept records valid under the old declaration?
/// Not a parser, schema registry, runtime or deployment validation.</summary>
public static class RacSyntheticDataContractComparison
{
    public enum FieldType { Text,Integer,Decimal,Boolean,Date }
    public sealed record Field(string Name,FieldType Type,bool Required,bool Nullable,int? MaxLength);
    public sealed record Contract(string Id,int Version,IReadOnlyList<Field> Fields);
    public sealed record Change(string FieldName,string Kind,bool Breaking);
    public sealed record Report(string Status,bool BackwardCompatible,IReadOnlyList<Change> Changes,string EvidenceSha256)
    {
        public bool DeploymentAuthorized=>false;
        public bool RegistryPersisted=>false;
        public bool RuntimeCompatibilityVerified=>false;
    }
    public static Report Compare(string mode,Contract previous,Contract proposed)
    {
        if(mode!="SYNTHETIC_ONLY")throw new ArgumentException("Fictional schemas only.");
        var a=Normalize(previous);var b=Normalize(proposed);
        if(a.Id!=b.Id||b.Version!=a.Version+1)
            throw new ArgumentException("Consecutive versions of the same fictional declaration required.");
        var oldFields=a.Fields.ToDictionary(x=>x.Name,StringComparer.Ordinal);
        var newFields=b.Fields.ToDictionary(x=>x.Name,StringComparer.Ordinal);
        var changes=new List<Change>();
        foreach(var name in oldFields.Keys.Concat(newFields.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            bool oldPresent=oldFields.TryGetValue(name,out var oldField);
            bool newPresent=newFields.TryGetValue(name,out var newField);
            void Add(string kind,bool breaking)=>changes.Add(new(name,kind,breaking));
            if(!oldPresent){Add(newField!.Required?"REQUIRED_ADDED":"OPTIONAL_ADDED",newField.Required);continue;}
            if(!newPresent){Add("FIELD_REMOVED",true);continue;}
            var x=oldField!;var y=newField!;
            if(x.Type!=y.Type)Add("TYPE_CHANGED",true);
            if(x.Required!=y.Required)Add(y.Required?"NOW_REQUIRED":"NOW_OPTIONAL",y.Required);
            if(x.Nullable!=y.Nullable)Add(y.Nullable?"NULLABILITY_WIDENED":"NULLABILITY_NARROWED",!y.Nullable);
            if(x.Type==FieldType.Text&&y.Type==FieldType.Text&&x.MaxLength!=y.MaxLength)
            {
                bool narrower=y.MaxLength.HasValue&&(!x.MaxLength.HasValue||y.MaxLength.Value<x.MaxLength.Value);
                Add(narrower?"TEXT_LIMIT_NARROWED":"TEXT_LIMIT_WIDENED",narrower);
            }
        }
        bool compatible=changes.All(x=>!x.Breaking);
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_CONTRACT_COMPARISON_V1",Previous=a,Proposed=b
        })));
        return new(compatible?"DECLARED_BACKWARD_COMPATIBLE":"DECLARED_BREAKING_CHANGE",
            compatible,Array.AsReadOnly(changes.ToArray()),digest);
    }

    internal static Contract Normalize(Contract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if(!DemoId(contract.Id)||contract.Version is <1 or >1_000_000||contract.Fields is null||
            contract.Fields.Count is <1 or >100)
            throw new ArgumentException("Invalid fictional data declaration.");
        var fields=contract.Fields.ToArray();
        if(fields.Any(f=>f is null||!DemoId(f.Name)||!Enum.IsDefined(f.Type)||
            f.MaxLength is <1 or >10000||(f.Type!=FieldType.Text&&f.MaxLength.HasValue))||
            fields.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=fields.Length)
            throw new ArgumentException("Invalid or duplicate declared field.");
        return contract with{Fields=Array.AsReadOnly(fields.OrderBy(x=>x.Name,StringComparer.Ordinal).ToArray())};
    }

    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
}
