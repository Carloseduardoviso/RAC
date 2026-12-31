using System.Text.Json;

namespace RAC.Application;

/// <summary>Human-selected documentary template and declared aggregate fixture counts only.</summary>
public static class RacSyntheticUniversityContentPlanReview
{
    private const int MaxRows=128;
    private const int MaxBytes=64*1024;

    public sealed record Declaration(string DeclarationId,string ModuleId,int? DeclaredRequiredMembers,
        int? DeclaredCatalogCoveredMembers);
    public sealed record DeclarationComparison(string DeclarationId,int DocumentOrder,int? DeclaredRequiredMembers,
        int? DeclaredCatalogCoveredMembers,int? RequiredMembersDelta,int? CatalogCoveredMembersDelta);
    public sealed record ModuleComparison(string ModuleId,int? CatalogPosition,int? ArchivedRequiredMembers,
        int? ArchivedCatalogCoveredMembers,IReadOnlyList<DeclarationComparison> Declarations,
        bool ConflictingRequiredCounts,bool ConflictingCoveredCounts)
    {
        public bool Conflict=>ConflictingRequiredCounts||ConflictingCoveredCounts;
    }
    public sealed record Report(string CatalogTemplate,string ArchiveSha256,DateTimeOffset AsOf,
        string ArchiveSourceStatus,string ArchiveVersionStatus,IReadOnlyList<string> ArchiveVersionIdentities,
        IReadOnlyList<ModuleComparison> Modules)
    {
        public string Scope=>"SYNTHETIC_ONLY";
        public bool ArchiveConflict=>ArchiveVersionIdentities.Count>1;
        public bool PracticeVerified=>false;
        public bool IndependentReviewVerified=>false;
        public bool CertificationAuthorized=>false;
        public bool CareerAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Compare(RacSyntheticUniversityCohortArchiveStore store,string identity,DateTimeOffset cutoff,
        string catalogTemplate,IReadOnlyList<Declaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(store);
        var input=Validate(declarations);
        // Catalogue content only; no member, individual plan, reviewer or assignment.
        var catalogue=RacOrganizationTrainingPolicy.DescribeSpecialistModules(catalogTemplate);
        var selected=store.Query(identity,cutoff);
        var alternatives=store.QueryAtCutoff(selected.AsOf);
        var identities=alternatives.Versions.Select(x=>x.ArchiveSha256).Order(StringComparer.Ordinal).ToArray();
        if(!identities.Contains(selected.ArchiveSha256,StringComparer.Ordinal))
            throw new InvalidDataException("Selected fictional document no longer present in cutoff view.");
        var cataloguePositions=catalogue.Select((module,index)=>(module,position:index+1))
            .ToDictionary(x=>x.module,x=>x.position,StringComparer.Ordinal);
        var archived=selected.Report.Modules.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var declared=input.Select((value,index)=>(value,order:index+1))
            .GroupBy(x=>x.value.ModuleId,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.ToArray(),StringComparer.Ordinal);
        var extra=archived.Keys.Union(declared.Keys,StringComparer.Ordinal)
            .Where(module=>!cataloguePositions.ContainsKey(module)).Order(StringComparer.Ordinal);
        var modules=catalogue.Concat(extra).Select(module=>
        {
            archived.TryGetValue(module,out var source);
            var comparisons=declared.TryGetValue(module,out var entries)?entries.Select(x=>
                new DeclarationComparison(x.value.DeclarationId,x.order,x.value.DeclaredRequiredMembers,
                    x.value.DeclaredCatalogCoveredMembers,source is null?null:source.RequiredMembers-x.value.DeclaredRequiredMembers,
                    source is null?null:source.CatalogCoveredMembers-x.value.DeclaredCatalogCoveredMembers)).ToArray()
                :Array.Empty<DeclarationComparison>();
            return new ModuleComparison(module,cataloguePositions.TryGetValue(module,out var position)?position:null,
                source?.RequiredMembers,source?.CatalogCoveredMembers,Array.AsReadOnly(comparisons),
                Conflicting(comparisons.Select(x=>x.DeclaredRequiredMembers)),
                Conflicting(comparisons.Select(x=>x.DeclaredCatalogCoveredMembers)));
        }).ToArray();
        return new(catalogTemplate,selected.ArchiveSha256,selected.AsOf,selected.Report.Status,
            alternatives.Status,Array.AsReadOnly(identities),Array.AsReadOnly(modules));
    }

    public static IReadOnlyList<Declaration> ReadDeclarations(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var buffer=new MemoryStream();
        var chunk=new byte[4096];
        int count;
        while((count=input.Read(chunk,0,chunk.Length))!=0)
        {
            if(buffer.Length+count>MaxBytes)throw new InvalidDataException("Fictional declaration document is too large.");
            buffer.Write(chunk,0,count);
        }
        var bytes=buffer.ToArray();
        try
        {
            var offset=bytes.Length>=3&&bytes[0]==0xef&&bytes[1]==0xbb&&bytes[2]==0xbf?3:0;
            using var document=JsonDocument.Parse(bytes.AsMemory(offset),new JsonDocumentOptions{MaxDepth=16});
            var root=document.RootElement;
            if(!ExactFields(root,"schemaVersion","scope","declarations")||
                NumberOrNull(root.GetProperty("schemaVersion"))!=1||
                RequiredText(root.GetProperty("scope"))!="SYNTHETIC_ONLY")
                throw new InvalidDataException("Invalid fictional declaration document schema.");
            var list=root.GetProperty("declarations");
            if(list.ValueKind!=JsonValueKind.Array||list.GetArrayLength()>MaxRows)
                throw new InvalidDataException("Invalid fictional declaration dimensions.");
            var rows=list.EnumerateArray().Select(item=>
            {
                if(!ExactFields(item,"declarationId","moduleId","declaredRequiredMembers","declaredCatalogCoveredMembers"))
                    throw new InvalidDataException("Invalid fictional declaration fields.");
                return new Declaration(RequiredText(item.GetProperty("declarationId")),RequiredText(item.GetProperty("moduleId")),
                    NumberOrNull(item.GetProperty("declaredRequiredMembers")),NumberOrNull(item.GetProperty("declaredCatalogCoveredMembers")));
            }).ToArray();
            return Array.AsReadOnly(Validate(rows));
        }
        catch(JsonException ex){throw new InvalidDataException("Unreadable fictional declaration document.",ex);}
        catch(ArgumentException ex){throw new InvalidDataException("Invalid fictional declaration rows.",ex);}
    }

    public static void ExportJson(Stream destination,RacSyntheticUniversityCohortArchiveStore store,string identity,
        DateTimeOffset cutoff,string catalogTemplate,IReadOnlyList<Declaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||destination.CanSeek&&(destination.Position!=0||destination.Length!=0))
            throw new ArgumentException("Use an empty fictional document destination.",nameof(destination));
        var report=Compare(store,identity,cutoff,catalogTemplate,declarations);
        destination.Write(JsonSerializer.SerializeToUtf8Bytes(new
        {SchemaVersion=1,DocumentType="SYNTHETIC_UNIVERSITY_CONTENT_PLAN_REVIEW",Report=report},
            new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true,NewLine="\n"}));
    }

    private static Declaration[] Validate(IReadOnlyList<Declaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        if(declarations.Count>MaxRows)throw new ArgumentException("Invalid fictional declaration dimensions.");
        var rows=declarations.ToArray();
        if(rows.Length>MaxRows||rows.Any(x=>x is null||!FixtureId(x.DeclarationId)||!ModuleId(x.ModuleId)||
            x.DeclaredRequiredMembers is <0 or >32||x.DeclaredCatalogCoveredMembers is <0 or >32||
            x.DeclaredRequiredMembers.HasValue&&x.DeclaredCatalogCoveredMembers.HasValue&&
            x.DeclaredCatalogCoveredMembers.Value>x.DeclaredRequiredMembers.Value)||
            rows.Select(x=>x.DeclarationId).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new ArgumentException("Invalid fictional declaration rows.");
        return rows;
    }
    private static bool Conflicting(IEnumerable<int?> counts)=>counts.Where(x=>x.HasValue).Distinct().Skip(1).Any();
    private static bool FixtureId(string? value)=>value is {Length:>5 and <=80}&&
        value.StartsWith("demo-",StringComparison.Ordinal)&&value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
    private static bool ModuleId(string? value)=>value is {Length:>1 and <=80}&&value[0] is >='A' and <='Z'&&
        value.All(c=>c is >='A' and <='Z' or >='0' and <='9' or '_');
    private static bool ExactFields(JsonElement element,params string[] names)=>element.ValueKind==JsonValueKind.Object&&
        element.EnumerateObject().Select(x=>x.Name).Order(StringComparer.Ordinal).SequenceEqual(names.Order(StringComparer.Ordinal));
    private static string RequiredText(JsonElement element)=>element.ValueKind==JsonValueKind.String&&element.GetString() is string value
        ?value:throw new InvalidDataException("Expected fictional declaration text.");
    private static int? NumberOrNull(JsonElement element)=>element.ValueKind==JsonValueKind.Null?null:
        element.ValueKind==JsonValueKind.Number&&element.TryGetInt32(out var number)?number:
            throw new InvalidDataException("Expected fictional declaration integer or null.");
}