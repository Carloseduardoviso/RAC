using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// In-memory point-in-time replay of declared revision metadata. Capture dates,
// source identity, and completeness must be independently proven by custody.
public static class RacPointInTimeSnapshot
{
    private const int MaximumKeys=250;
    private const int MaximumRevisionsPerKey=100;
    private const int MaximumInput=5000;
    public sealed record DataContract(string DatasetId,string SchemaId,string SourceId,
        IReadOnlyList<string> RequiredKeys);
    public sealed record Revision(string ContractSha256,string Key,int Version,DateTimeOffset EffectiveUtc,
        DateTimeOffset PublishedUtc,DateTimeOffset CapturedUtc,string PayloadSha256,string? PreviousRevisionSha256);
    public sealed record Snapshot(string ContractSha256,DateTimeOffset CutoffUtc,string SnapshotSha256,
        int EligibleRevisionCount,IReadOnlyList<Revision> Rows)
    {
        public bool SourceAuthenticityVerified=>false;
        public bool HistoricalCompletenessVerified=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static string CreateContractHash(DataContract contract)=>ContractHash(ValidateContract(contract));
    public static string CreateRevisionHash(Revision row)=>RevisionHash(ValidateRevision(row));

    public static Snapshot Build(DataContract contract,IReadOnlyList<Revision> revisions,DateTimeOffset cutoff)
    {
        var expected=ValidateContract(contract);
        var contractHash=ContractHash(expected);
        ArgumentNullException.ThrowIfNull(revisions);
        if(cutoff==default||revisions.Count>MaximumInput)
            throw new ArgumentException("Invalid cutoff or input capacity.");
        cutoff=cutoff.ToUniversalTime();
        var input=revisions.ToArray();
        if(input.Length>MaximumInput||input.Any(row=>row is null))
            throw new ArgumentException("Invalid revision metadata.");
        var allowed=expected.RequiredKeys.ToHashSet(StringComparer.Ordinal);

        // Filter on local capture time alone before inspecting other metadata.
        // Future captured revisions cannot change earlier output, counts, or hashes.
        var eligible=input.Where(row=>row.CapturedUtc<=cutoff).Select(ValidateRevision)
            .OrderBy(row=>row.Key,StringComparer.Ordinal).ThenBy(row=>row.Version).ToArray();
        if(eligible.Any(row=>row.ContractSha256!=contractHash||!allowed.Contains(row.Key))||
            !eligible.Select(row=>row.Key).ToHashSet(StringComparer.Ordinal).SetEquals(allowed))
            throw new ArgumentException("Missing or unexpected contract coverage at cutoff.");

        var latest=new List<Revision>(allowed.Count);
        var lineage=new List<string>(eligible.Length);
        foreach(var group in eligible.GroupBy(row=>row.Key,StringComparer.Ordinal))
        {
            Revision? previous=null;
            string? previousHash=null;
            foreach(var row in group)
            {
                if(previous is null?row.Version!=1||row.PreviousRevisionSha256 is not null:
                    row.Version!=previous.Version+1||row.EffectiveUtc!=previous.EffectiveUtc||
                    row.PublishedUtc<previous.PublishedUtc||row.CapturedUtc<=previous.CapturedUtc||
                    row.PreviousRevisionSha256!=previousHash)
                    throw new ArgumentException("Incomplete, conflicting or nonmonotonic eligible revision chain.");
                previousHash=RevisionHash(row);
                lineage.Add(previousHash);
                previous=row;
            }
            latest.Add(previous!);
        }
        var digest=Hash(new{Schema="RAC_DATA_POINT_IN_TIME_V1",ContractSha256=contractHash,
            CutoffUtc=cutoff,EligibleRevisionSha256=lineage.ToArray()});
        return new(contractHash,cutoff,digest,eligible.Length,Array.AsReadOnly(latest.ToArray()));
    }

    private static DataContract ValidateContract(DataContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if(!Id(contract.DatasetId)||!Id(contract.SchemaId)||!Id(contract.SourceId)||
            contract.RequiredKeys is null||contract.RequiredKeys.Count is <1 or >MaximumKeys)
            throw new ArgumentException("Invalid data contract.");
        var keys=contract.RequiredKeys.ToArray();
        if(keys.Length is <1 or >MaximumKeys||keys.Any(key=>!Id(key))||
            keys.Distinct(StringComparer.Ordinal).Count()!=keys.Length)
            throw new ArgumentException("Invalid or duplicate required key.");
        return contract with{RequiredKeys=Array.AsReadOnly(keys.OrderBy(key=>key,StringComparer.Ordinal).ToArray())};
    }

    private static Revision ValidateRevision(Revision row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if(!Id(row.Key)||!Digest(row.ContractSha256)||!Digest(row.PayloadSha256)||
            row.Version is <1 or >MaximumRevisionsPerKey||
            (row.Version==1?row.PreviousRevisionSha256 is not null:!Digest(row.PreviousRevisionSha256))||
            row.EffectiveUtc==default||row.PublishedUtc<row.EffectiveUtc||row.CapturedUtc<row.PublishedUtc)
            throw new ArgumentException("Invalid revision identity, lineage, or time.");
        return row with{EffectiveUtc=row.EffectiveUtc.ToUniversalTime(),PublishedUtc=row.PublishedUtc.ToUniversalTime(),
            CapturedUtc=row.CapturedUtc.ToUniversalTime()};
    }

    private static string ContractHash(DataContract contract)=>Hash(new{Schema="RAC_DATA_CONTRACT_V1",Contract=contract});
    private static string RevisionHash(Revision row)=>Hash(new{Schema="RAC_DATA_REVISION_V1",Revision=row});
    private static string Hash<T>(T item)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
    private static bool Id(string? value)=>value is {Length:>0 and <=96}&&value[0] is >= 'a' and <= 'z'&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static bool Digest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
