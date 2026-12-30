using System.Security.Cryptography;
using System.Text.Json;
using Catalog=RAC.MasterCli.MasterCapabilityCatalog.CatalogReport;
using Impact=RAC.MasterCli.MasterProjectGraphImpact.Report;

namespace RAC.MasterCli;

/// <summary>Relates existing catalog references to the closest project directory and
/// the pinned literal project graph. This is project-level reachability, not measured
/// dependency of a capability, proof of source ownership, or operational readiness.</summary>
public static class MasterCapabilityDependencyMap
{
    public sealed record Capability(string Id,string Category,string Name,string Source,
        string VerificationState,string? Project,IReadOnlyList<string> DirectDependencies,
        IReadOnlyList<string> IndirectDependencies)
    {
        public bool CapabilityRuntimeVerified=>false;
        public bool Homologated=>false;
    }
    public sealed record ProjectGroup(string Project,IReadOnlyList<string> CapabilityIds);
    public sealed record Report(string CommitId,int CatalogSchemaVersion,string Status,bool MappingComplete,
        string? GraphSha256,string? EvidenceSha256,IReadOnlyList<Capability> Capabilities,
        IReadOnlyList<ProjectGroup> ProjectGroups,IReadOnlyList<string> UnmappedIds)
    {
        public string CatalogOrigin=>"CURRENT_CHECKOUT_SOURCE_PRESENCE";
        public bool CatalogCommitVerified=>false;
        public int HomologatedCapabilities=>0;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Command(string root,string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length!=3||args[0]!="mapa-dependencias-capacidades"||args[1]!="--commit")
            throw new ArgumentException("Use mapa-dependencias-capacidades --commit <sha40>.");
        var impact=MasterProjectGraphImpact.Analyze(MasterProjectGraph.Query(root,args[2]));
        return Analyze(MasterCapabilityCatalog.Analyze(root),impact);
    }

    public static Report Analyze(Catalog catalog,Impact impact)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(impact);
        if(catalog.schemaVersion!=1||catalog.modo!="SOMENTE_LEITURA"||catalog.itens is null||
            catalog.total!=catalog.itens.Length||catalog.total is <1 or >10_000||catalog.homologados!=0||
            catalog.itens.Any(x=>x is null||string.IsNullOrWhiteSpace(x.id)||x.homologado||x.tradingAutorizado)||
            catalog.itens.Select(x=>x.id).Distinct(StringComparer.Ordinal).Count()!=catalog.total)
            throw new ArgumentException("Invalid consultative catalog.");
        if(!impact.AnalysisComplete||impact.GraphSha256 is null||impact.EvidenceSha256 is null)
            return new(impact.CommitId,catalog.schemaVersion,"INCOMPLETE_GRAPH",false,null,null,[],[],[]);

        var rows=new List<Capability>();
        foreach(var item in catalog.itens.OrderBy(x=>x.id,StringComparer.Ordinal))
        {
            var chosen=ResolveProject(impact.Projects,item.arquivoFonte);
            rows.Add(new(item.id,item.categoria,item.nome,item.arquivoFonte,item.estadoVerificacao,chosen?.Project,
                chosen?.DirectDependencies??[],chosen?.IndirectDependencies??[]));
        }
        var groups=rows.Where(x=>x.Project is not null).GroupBy(x=>x.Project!,StringComparer.Ordinal)
            .OrderBy(x=>x.Key,StringComparer.Ordinal)
            .Select(x=>new ProjectGroup(x.Key,Array.AsReadOnly(x.Select(r=>r.Id).ToArray()))).ToArray();
        var unmapped=rows.Where(x=>x.Project is null).Select(x=>x.Id).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_CAPABILITY_PROJECT_MAP_V1",impact.CommitId,impact.GraphSha256,
            ImpactSha256=impact.EvidenceSha256,CatalogSchemaVersion=catalog.schemaVersion,
            Catalog=catalog.itens.OrderBy(x=>x.id,StringComparer.Ordinal),Mappings=rows
        })));
        return new(impact.CommitId,catalog.schemaVersion,unmapped.Length==0?"PROJECT_LEVEL_MAPPING":"UNMAPPED_CAPABILITIES",
            unmapped.Length==0,impact.GraphSha256,digest,rows.AsReadOnly(),Array.AsReadOnly(groups),Array.AsReadOnly(unmapped));
    }

    internal static MasterProjectGraphImpact.ProjectImpact? ResolveProject(
        IReadOnlyList<MasterProjectGraphImpact.ProjectImpact> projects,string? source)
    {
        if(!CanonicalSource(source))return null;
        var matches=projects.Select(x=>
        {
            int separator=x.Project.LastIndexOf('/');
            return (Impact:x,Directory:separator>0?x.Project[..(separator+1)]:null);
        }).Where(x=>x.Directory is not null&&source!.StartsWith(x.Directory,StringComparison.Ordinal))
            .OrderByDescending(x=>x.Directory!.Length).ToArray();
        return matches.Length>0&&(matches.Length==1||matches[0].Directory!.Length>matches[1].Directory!.Length)
            ?matches[0].Impact:null;
    }

    private static bool CanonicalSource(string? source)=>
        !string.IsNullOrWhiteSpace(source)&&!source.Contains('\\')&&!source.Contains(':')&&
        source.Split('/').All(x=>x.Length>0&&x!="."&&x!="..");
}
