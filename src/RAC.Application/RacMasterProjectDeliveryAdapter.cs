using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.Application;

/// <summary>
/// Read-only adapter for fixed local Master Plan documents under a trusted
/// application-selected repository root; never use a user-supplied upload path.
/// Matches inventory membership/checklists, not technical maturity or acceptance.
/// </summary>
public static class RacMasterProjectDeliveryAdapter
{
    private const int MaxInventoryBytes=1_048_576;
    private const int MaxProgressBytes=8_388_608;
    private const int MaxRequirements=10_000;
    private const string Source="docs/RAC-MASTER-INVENTARIO.md";
    private static readonly Regex Entry=new(@"^- \[([ xX])\] \*\*(\d{2}(?:\.\d{2})+)\*\* (.+)$",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    public sealed record Report(int KnownRequirementCount,string InventorySha256,string ProgressSha256,
        string SnapshotSha256,string? BoundPlanSha256,RacProjectDeliveryReport Plan)
    {
        public bool InventoryMembershipMatched=>true;
        public bool IndependentEvidenceVerified=>false;
        public bool HomologationAuthorized=>false;
        public bool GitSynchronizationAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Evaluate(string trustedRepositoryRoot,IReadOnlyList<RacProjectDeliveryItem> items,
        IReadOnlyList<RacProjectAcceptanceEvidence> reviews,DateTimeOffset asOf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trustedRepositoryRoot);
        if(!Path.IsPathFullyQualified(trustedRepositoryRoot)||trustedRepositoryRoot.StartsWith(@"\\",StringComparison.Ordinal)||
            trustedRepositoryRoot.StartsWith("//",StringComparison.Ordinal))
            throw new ArgumentException("Local absolute repository root required.",nameof(trustedRepositoryRoot));
        var root=Path.GetFullPath(trustedRepositoryRoot);
        var inventoryPath=Path.Combine(root,"docs","RAC-MASTER-INVENTARIO.md");
        var progressPath=Path.Combine(root,"docs","RAC-MASTER-PROGRESSO.json");
        EnsureNoReparsePoints(inventoryPath);
        EnsureNoReparsePoints(progressPath);
        // Hold both read handles together; FileShare.Read rejects concurrent
        // opens for writing/deleting on Windows. Caller owns root permissions.
        using var inventoryStream=new FileStream(inventoryPath,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var progressStream=new FileStream(progressPath,FileMode.Open,FileAccess.Read,FileShare.Read);
        var inventoryBytes=ReadBounded(inventoryStream,MaxInventoryBytes);
        var progressBytes=ReadBounded(progressStream,MaxProgressBytes);
        var known=ReadInventory(inventoryBytes);
        MatchProgress(progressBytes,known);
        var inventoryDigest=Digest(inventoryBytes);
        var progressDigest=Digest(progressBytes);
        var snapshot=Hash(new{Schema="RAC_MASTER_PROJECT_SNAPSHOT_V1",InventorySha256=inventoryDigest,ProgressSha256=progressDigest});
        var plan=RacProjectDeliveryPlanning.Evaluate(known.Keys.Order(StringComparer.Ordinal).ToArray(),items,reviews,asOf);
        var binding=plan.EvidenceSha256 is null?null:Hash(new{
            Schema="RAC_MASTER_PROJECT_PLAN_BINDING_V1",SnapshotSha256=snapshot,PlanSha256=plan.EvidenceSha256});
        return new(known.Count,inventoryDigest,progressDigest,snapshot,binding,plan);
    }

    private static Dictionary<string,string> ReadInventory(byte[] bytes)
    {
        var known=new Dictionary<string,string>(StringComparer.Ordinal);
        try
        {
            using var reader=new StringReader(new UTF8Encoding(false,true).GetString(bytes,SkipBom(bytes),bytes.Length-SkipBom(bytes)));
            while(reader.ReadLine() is { } line)
            {
                if(!line.StartsWith("- [",StringComparison.Ordinal))continue;
                var match=Entry.Match(line);
                if(!match.Success)throw new InvalidDataException("Malformed inventory checkbox.");
                var id=match.Groups[2].Value;
                if(!ValidRequirement(id)||!known.TryAdd(id,match.Groups[1].Value==" "?"NAO_MARCADO":"MARCADO")||
                    known.Count>MaxRequirements)
                    throw new InvalidDataException("Invalid or duplicate inventory requirement.");
            }
        }
        catch(DecoderFallbackException ex){throw new InvalidDataException("Invalid inventory UTF-8.",ex);}
        if(known.Count==0)throw new InvalidDataException("Inventory has no requirements.");
        return known;
    }

    private static void MatchProgress(byte[] bytes,Dictionary<string,string> known)
    {
        try
        {
            using var document=JsonDocument.Parse(bytes.AsMemory(SkipBom(bytes)),new JsonDocumentOptions{MaxDepth=24});
            var root=document.RootElement;
            RejectDuplicateProperties(root);
            if(root.GetProperty("schemaVersion").GetInt32()!=1||root.GetProperty("modo").GetString()!="SOMENTE_LEITURA"||
                root.GetProperty("fonte").GetString()!=Source||root.GetProperty("homologados").GetInt32()!=0||
                root.GetProperty("percentualGlobalDisponivel").GetBoolean()||
                root.GetProperty("totalRequisitos").GetInt32()!=known.Count||
                root.GetProperty("checklistMarcado").GetInt32()!=known.Values.Count(x=>x=="MARCADO"))
                throw new InvalidDataException("Progress summary does not match documented inventory.");
            var rows=root.GetProperty("requisitos");
            if(rows.GetArrayLength()!=known.Count)throw new InvalidDataException("Progress row count mismatch.");
            var seen=new HashSet<string>(StringComparer.Ordinal);
            int mapped=0;
            foreach(var row in rows.EnumerateArray())
            {
                var id=row.GetProperty("id").GetString();
                if(!ValidRequirement(id)||!seen.Add(id!)||!known.TryGetValue(id!,out var checkbox)||
                    row.GetProperty("etapa").GetInt32()!=int.Parse(id![..2],CultureInfo.InvariantCulture)||
                    row.GetProperty("checklist").GetString()!=checkbox||row.GetProperty("homologado").GetBoolean()||
                    !row.GetProperty("requerRevisaoHumana").GetBoolean())
                    throw new InvalidDataException("Progress requirement membership/checklist not verified.");
                var code=ReadMappedCount(row.GetProperty("codigoMapeado"));
                var tests=ReadMappedCount(row.GetProperty("testesMapeados"));
                if(code>0&&tests>0)mapped++;
            }
            if(root.GetProperty("codigoETestesMapeados").GetInt32()!=mapped||seen.Count!=known.Count)
                throw new InvalidDataException("Progress count or coverage mismatch.");
        }
        catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {throw new InvalidDataException("Invalid progress document.",ex);}
    }

    private static int ReadMappedCount(JsonElement element)
    {
        var count=element.GetArrayLength();
        if(element.EnumerateArray().Any(x=>x.ValueKind!=JsonValueKind.String||string.IsNullOrWhiteSpace(x.GetString())))
            throw new InvalidDataException("Invalid mapped reference metadata.");
        return count; // Paths are declarations; adapter never opens them.
    }

    private static void RejectDuplicateProperties(JsonElement node)
    {
        if(node.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var prop in node.EnumerateObject())
            {
                if(!names.Add(prop.Name))throw new InvalidDataException("Duplicate progress JSON property.");
                RejectDuplicateProperties(prop.Value);
            }
        }
        else if(node.ValueKind==JsonValueKind.Array)
            foreach(var child in node.EnumerateArray())RejectDuplicateProperties(child);
    }

    private static byte[] ReadBounded(FileStream stream,int maxBytes)
    {
        var length=stream.Length;
        if(length<1||length>maxBytes)throw new InvalidDataException("Master document outside size limits.");
        var bytes=new byte[(int)length];
        try{stream.ReadExactly(bytes);}
        catch(EndOfStreamException ex){throw new InvalidDataException("Master document changed during read.",ex);}
        if(stream.ReadByte()!=-1||stream.Length!=length)throw new InvalidDataException("Master document changed during read.");
        return bytes;
    }

    // Trusted local root only. Reject links in every component before opening.
    // Attribute checks are not atomic against hostile directory replacement.
    private static void EnsureNoReparsePoints(string path)
    {
        var root=Path.GetPathRoot(path)!;
        var current=root;
        if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("Linked master document root not permitted.");
        foreach(var component in path[root.Length..].Split([Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries))
        {
            current=Path.Combine(current,component);
            if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Linked master document path not permitted.");
        }
        if((File.GetAttributes(path)&FileAttributes.Directory)!=0)throw new InvalidDataException("Master document must be a file.");
    }

    private static bool ValidRequirement(string? value)=>value is {Length:>=5 and <=32}&&
        value.Split('.').All(x=>x.Length==2&&x.All(char.IsAsciiDigit));
    private static int SkipBom(byte[] bytes)=>bytes.AsSpan().StartsWith(new byte[]{0xEF,0xBB,0xBF})?3:0;
    private static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static string Hash<T>(T value)=>Digest(JsonSerializer.SerializeToUtf8Bytes(value));
}
