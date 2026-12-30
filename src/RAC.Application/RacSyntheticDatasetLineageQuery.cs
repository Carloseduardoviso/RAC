using System.Security.Cryptography;
using System.Text.Json;
using Inventory = RAC.Application.RacSyntheticDatasetDeclarationInventory;
using Registry = RAC.Application.RacSyntheticDataContractRegistry;
using Archive = RAC.Application.RacSyntheticPointInTimeArchive;
using Contract = RAC.Application.RacSyntheticDataContractComparison.Contract;

namespace RAC.Application;

/// <summary>
/// Read-only lineage of explicitly linked fictional catalog metadata, one versioned
/// field declaration and a portable temporal snapshot. The binding is a caller
/// declaration, not evidence that any source or payload is authentic or authorized.
/// </summary>
public static class RacSyntheticDatasetLineageQuery
{
    public sealed record Binding(string CatalogDatasetId,string CatalogSourceReference,
        string TemporalDatasetId,string TemporalSourceId,string SchemaId,string ContractId,
        int ContractVersion,IReadOnlyList<string> RequiredKeys);

    public sealed record Report(Inventory.Entry Card,Inventory.Report CardSummary,Contract SelectedContract,
        Binding Binding,Archive.ArchivedSnapshot Archive,string SelectedContractSha256,string EvidenceSha256);

    public static Report Inspect(IReadOnlyList<Inventory.Entry> catalog,Registry.Registry registry,
        Binding binding,Archive.ArchivedSnapshot archive)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(archive);
        if(catalog.Count>100)
            throw new ArgumentException("Invalid fictional catalog capacity.",nameof(catalog));
        var cards=catalog.ToArray();
        _=Inventory.Summarize(cards);
        var card=cards.SingleOrDefault(x=>x.DatasetId==binding.CatalogDatasetId);
        if(card is null||card.SourceReference is null||card.SourceReference!=binding.CatalogSourceReference)
            throw new ArgumentException("Missing or mismatched fictional catalog binding.",nameof(binding));

        // A temporal schema label is opaque, not a registry version convention.
        // The association is explicit, and all identifiers use exact ordinal equality.
        var temporal=archive.Contract;
        if(temporal.DatasetId!=binding.TemporalDatasetId||temporal.SourceId!=binding.TemporalSourceId||
            temporal.SchemaId!=binding.SchemaId||binding.RequiredKeys is null||
            binding.RequiredKeys.Count is <1 or >250)
            throw new ArgumentException("Mismatched fictional temporal binding.",nameof(binding));
        var keys=binding.RequiredKeys.ToArray();
        if(keys.Length is <1 or >250)
            throw new ArgumentException("Invalid fictional key binding.",nameof(binding));
        keys=keys.Order(StringComparer.Ordinal).ToArray();
        // Temporal fact keys express coverage, not field names or field validation.
        if(!keys.SequenceEqual(temporal.RequiredKeys,StringComparer.Ordinal))
            throw new ArgumentException("Mismatched fictional required keys.",nameof(binding));
        var canonical=binding with{RequiredKeys=Array.AsReadOnly(keys)};
        var selected=registry.Find(binding.ContractId,binding.ContractVersion)
            ??throw new ArgumentException("Exact fictional contract version unavailable.",nameof(binding));

        // Bind only the selected immutable declaration, never unrelated or future registry history.
        var selectedDigest=Hash(new{Schema="RAC_SYNTHETIC_SELECTED_CONTRACT_V1",Contract=selected});
        var evidence=Hash(new
        {
            Schema="RAC_SYNTHETIC_DATASET_LINEAGE_V1",Card=card,Binding=canonical,
            SelectedContractSha256=selectedDigest,
            archive.View.ContractSha256,archive.View.SnapshotSha256
        });
        return new(card,Inventory.Summarize([card]),selected,canonical,archive,selectedDigest,evidence);
    }

    private static string Hash<T>(T item)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
}