using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Inventory=RAC.Application.RacSyntheticDatasetDeclarationInventory;
using Registry=RAC.Application.RacSyntheticDataContractRegistry;
using Archive=RAC.Application.RacSyntheticPointInTimeArchive;
using Lineage=RAC.Application.RacSyntheticDatasetLineageQuery;
using Transition=RAC.Application.RacSyntheticDatasetContractTransitionReview;
using Validator=RAC.Application.RacSyntheticDataRecordValidation;
using Contract=RAC.Application.RacSyntheticDataContractComparison.Contract;

namespace RAC.Application;

/// <summary>
/// Offline examination of explicitly supplied fictional bytes that match the declared
/// selected revision hashes. Matching a declaration is not proof of independent
/// custody, historical completeness, runtime compatibility or authority.
/// </summary>
public static class RacSyntheticDatasetPayloadTransition
{
    private const int MaxRows=250;
    private const int MaxPayloadBytes=64*1024;
    private const int MaxTotalBytes=4*1024*1024;
    private static readonly UTF8Encoding Utf8=new(false,true);

    public sealed record Payload(string Key,byte[] Bytes);
    public sealed record RowValidation(string Key,int SelectedRevisionVersion,string PayloadSha256,
        Validator.Result Source,Validator.Result? Target);
    public sealed record Result(Transition.Report Transition,IReadOnlyList<RowValidation> Rows)
    {
        public bool SourceAuthenticityVerified=>false;
        public bool HistoricalCompletenessVerified=>false;
        public bool RuntimeCompatibilityVerified=>false;
        public bool DeploymentAuthorized=>false;
        public bool SchemaActivated=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool TrainingAuthorized=>false;
    }

    public static Result Inspect(IReadOnlyList<Inventory.Entry> catalog,Registry.Registry registry,
        Lineage.Binding binding,Archive.ArchivedSnapshot archive,int? targetVersion,
        IReadOnlyList<Payload> payloads)
    {
        var transition=Transition.Inspect(catalog,registry,binding,archive,targetVersion);
        var selected=transition.Lineage.Archive.View.Rows;
        ArgumentNullException.ThrowIfNull(payloads);
        if(payloads.Count>MaxRows||payloads.Count!=selected.Count)
            throw new ArgumentException("Exact fictional selected payload coverage is required.",nameof(payloads));

        // Copy bounded input once. Hash and parse these same bytes; do not normalize
        // JSON or substitute a later revision merely because its contents are valid.
        var expected=selected.ToDictionary(x=>x.Key,StringComparer.Ordinal);
        var snapshots=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        var total=0;
        foreach(var item in payloads)
        {
            if(item is null||item.Key is null||item.Bytes is null||item.Bytes.Length>MaxPayloadBytes||
                !expected.TryGetValue(item.Key,out var revision)||snapshots.ContainsKey(item.Key))
                throw new ArgumentException("Invalid, missing or duplicate fictional payload binding.",nameof(payloads));
            total+=item.Bytes.Length;
            if(total>MaxTotalBytes)
                throw new ArgumentException("Fictional selected payload bytes exceed limit.",nameof(payloads));
            var bytes=item.Bytes.ToArray();
            if(Convert.ToHexString(SHA256.HashData(bytes))!=revision.PayloadSha256)
                throw new ArgumentException("Fictional selected payload digest does not match.",nameof(payloads));
            snapshots.Add(item.Key,bytes);
        }
        if(snapshots.Count!=expected.Count)
            throw new ArgumentException("Exact fictional selected payload coverage is required.",nameof(payloads));

        var source=transition.Lineage.SelectedContract;
        var target=transition.TargetContract;
        var rows=new List<RowValidation>(selected.Count);
        foreach(var row in selected)
        {
            var bytes=snapshots[row.Key];
            Validator.Result sourceValidation;
            Validator.Result? targetValidation;
            try
            {
                // Strict UTF8 and bounded depth; ordinary JSON validation uses the
                // existing version-specific declaration with no coercion.
                _=Utf8.GetCharCount(bytes);
                using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=16});
                // JsonDocument decodes escaped strings lazily; check them before handing
                // the tree to the declaration validator, without echoing exceptions.
                RequireDecodedStrings(document.RootElement);
                sourceValidation=Validate(registry,source,document.RootElement);
                targetValidation=target is null?null:Validate(registry,target,document.RootElement);
            }
            catch(Exception ex) when(ex is JsonException or DecoderFallbackException)
            {
                sourceValidation=Malformed(registry,source);
                targetValidation=target is null?null:Malformed(registry,target);
            }
            rows.Add(new(row.Key,row.Version,row.PayloadSha256,sourceValidation,targetValidation));
        }
        return new(transition,Array.AsReadOnly(rows.ToArray()));
    }

    private static void RequireDecodedStrings(JsonElement element)
    {
        // The document is alive and each accessor is used only for its own kind.
        // InvalidOperationException here therefore reflects lazy string decoding.
        try
        {
            switch(element.ValueKind)
            {
                case JsonValueKind.String:
                    _=element.GetString();
                    break;
                case JsonValueKind.Object:
                    foreach(var property in element.EnumerateObject())
                    {
                        _=property.Name;
                        RequireDecodedStrings(property.Value);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach(var value in element.EnumerateArray())RequireDecodedStrings(value);
                    break;
            }
        }
        catch(InvalidOperationException)
        {
            throw new JsonException("Malformed fictional JSON string.");
        }
    }

    private static Validator.Result Validate(Registry.Registry registry,Contract contract,JsonElement record)
    {
        var result=Validator.Validate("SYNTHETIC_ONLY",registry,contract.Id,contract.Version,record);
        // Never echo arbitrary properties from supplied JSON. Retain only names
        // of declared fields and fixed diagnostic codes.
        var names=contract.Fields.Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
        var findings=result.Findings.Select(x=>names.Contains(x.FieldName)?x:x with{FieldName=""})
            .Distinct().OrderBy(x=>x.FieldName,StringComparer.Ordinal).ThenBy(x=>x.Code,StringComparer.Ordinal).ToArray();
        return result with{Findings=Array.AsReadOnly(findings)};
    }

    private static Validator.Result Malformed(Registry.Registry registry,Contract contract)=>
        new(false,contract.Id,contract.Version,registry.EvidenceSha256,
            Array.AsReadOnly(new Validator.Finding[]{new("","INVALID_JSON")}));
}
