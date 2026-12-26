using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// Observed NuGet target edges from one existing local restore artifact. The
// pinned declarations are a comparison context, not authenticated provenance.
public static class MasterResolvedCacheGraph
{
    private const string Schema="RAC_RESOLVED_CACHE_GRAPH_V1";
    private const int MaxTargets=8,MaxNodes=512,MaxTotalNodes=2048,MaxEdges=8192,MaxDependencies=128;
    private static readonly Regex NameToken=new(@"\A[A-Za-z0-9]+(?:[._-][A-Za-z0-9]+)*\z",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex VersionToken=new(@"\A[0-9]+(?:\.[0-9]+){1,3}(?:-[A-Za-z0-9]+(?:[.-][A-Za-z0-9]+)*)?(?:\+[A-Za-z0-9]+(?:[.-][A-Za-z0-9]+)*)?\z",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex TargetToken=new(@"\A[A-Za-z0-9][A-Za-z0-9.-]{0,79}(?:/[A-Za-z0-9][A-Za-z0-9.-]{0,79})?\z",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    public sealed record Node(string Name,string Version,string Kind,bool DirectDeclared);
    public sealed record Edge(string FromName,string FromVersion,string ToName,string ToVersion);
    public sealed record TargetRow(string Target,IReadOnlyList<Node> Nodes,IReadOnlyList<Edge> Edges);
    public sealed record Report(string ComparisonCommit,bool ComparisonCommitVerified,string Project,string Status,
        bool CacheGraphObserved,bool DirectDeclarationsMatch,string? ProjectionSha256,int TargetCount,
        int PackageNodeCount,int ProjectNodeCount,int EdgeCount,IReadOnlyList<TargetRow> Targets)
    {
        public bool ArtifactCommitBindingVerified=>false;
        public bool FreshnessVerified=>false;
        public bool PackageIntegrityVerified=>false;
        public bool LicensesVerified=>false;
        public bool VulnerabilitiesVerified=>false;
        public bool RuntimeGraphVerified=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Command(string root,string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args is not ["grafo-dependencias-cache","--commit",_, "--project",_])
            throw new ArgumentException("Use grafo-dependencias-cache --commit <sha40> --project <known csproj>.");
        return Query(root,args[2],args[4]);
    }

    internal sealed record PackageClaim(string Name,string Version,bool DirectDeclared,string? Sha512);

    public static Report Query(string root,string commit,string project)=>QueryCore(root,commit,project,null);

    // Claims are available only to the local archive comparison and are
    // captured from the same strict graph parse, never from a second read.
    internal static (Report Graph,IReadOnlyList<PackageClaim>? Claims) QueryWithPackageClaims(string root,string commit,string project)
    {
        IReadOnlyList<PackageClaim>? claims=null;
        var graph=QueryCore(root,commit,project,observed=>claims=observed);
        return (graph,graph.CacheGraphObserved?claims:null);
    }

    private static Report QueryCore(string root,string commit,string project,Action<IReadOnlyList<PackageClaim>>? observeClaims)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var known=MasterArchitectureGuard.KnownProjects();
        if(!MasterPinnedGitMetadata.IsObjectId(commit)||!known.Contains(project,StringComparer.Ordinal))
            throw new ArgumentException("Commit SHA-1 literal e projeto permitido obrigatorios.");
        bool verified=false;
        Report Incomplete(string status)=>new(commit,verified,project,status,false,false,null,0,0,0,0,[]);
        try
        {
            root=Path.GetFullPath(root);
            if(!MasterArchitectureGuard.SafeRoot(root))return Incomplete("CACHE_METADATA_UNAVAILABLE");
            var declared=MasterDeclaredDependencyInventory.Query(root,commit);
            verified=declared.CommitVerified;
            if(!declared.DeclaredInventoryComplete)return Incomplete("CACHE_COMPARISON_UNAVAILABLE");
            var row=declared.Projects.Single(x=>x.Project==project);
            // Fixed known project, only its exact obj artifact. Never read
            // a path selected from restore metadata or enumerate a cache.
            var relative=project[..project.LastIndexOf('/')] + "/obj/project.assets.json";
            if(!MasterProjectCoverage.IsSafeFile(root,project)||!MasterProjectCoverage.IsSafeFile(root,relative))
                return Incomplete("CACHE_METADATA_MISSING");
            using var stream=File.Open(Path.Combine(root,relative),FileMode.Open,FileAccess.Read,FileShare.Read);
            var bytes=ImprovementBoundedFile.Read(stream);
            try
            {
                ReadOnlyMemory<byte> input=bytes;
                if(input.Span.StartsWith(new byte[]{0xEF,0xBB,0xBF}))input=input[3..];
                using var doc=JsonDocument.Parse(input,new JsonDocumentOptions{MaxDepth=64,AllowDuplicateProperties=false});
                var direct=row.Packages.ToDictionary(x=>x.PackageId,x=>x.DeclaredVersion,StringComparer.OrdinalIgnoreCase);
                var targets=ReadTargets(doc.RootElement,Path.GetFileNameWithoutExtension(project),
                    known.Select(Path.GetFileNameWithoutExtension).OfType<string>().ToHashSet(StringComparer.Ordinal),direct);
                if(!MasterProjectCoverage.IsSafeFile(root,relative))return Incomplete("CACHE_METADATA_UNAVAILABLE");
                if(observeClaims is not null)
                {
                    var libraries=doc.RootElement.GetProperty("libraries");
                    var claims=targets.SelectMany(t=>t.Nodes).Where(n=>n.Kind=="PACKAGE")
                        .GroupBy(n=>(n.Name,n.Version))
                        .OrderBy(g=>g.Key.Name,StringComparer.Ordinal).ThenBy(g=>g.Key.Version,StringComparer.Ordinal)
                        .Select(g=>
                        {
                            var library=libraries.GetProperty(g.Key.Name+"/"+g.Key.Version);
                            var hash=library.TryGetProperty("sha512",out var value)&&value.ValueKind==JsonValueKind.String
                                ?value.GetString():null;
                            return new PackageClaim(g.Key.Name,g.Key.Version,g.Any(n=>n.DirectDeclared),hash);
                        }).ToArray();
                    observeClaims(Array.AsReadOnly(claims));
                }

                var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Schema,ComparisonCommit=commit,Project=project,DeclaredInventorySha256=declared.InventorySha256,Targets=targets
                })));
                return new(commit,verified,project,"CACHE_TARGET_GRAPH_OBSERVED",true,true,digest,targets.Length,
                    targets.Sum(t=>t.Nodes.Count(n=>n.Kind=="PACKAGE")),targets.Sum(t=>t.Nodes.Count(n=>n.Kind=="PROJECT")),
                    targets.Sum(t=>t.Edges.Count),Array.AsReadOnly(targets));
            }
            finally{Array.Clear(bytes);}
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or
            JsonException or InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException or OperationCanceledException)
        {return Incomplete("CACHE_METADATA_UNAVAILABLE");}
    }

    private sealed record Library(string Name,string Version,string Kind);
    private static TargetRow[] ReadTargets(JsonElement root,string expectedProject,HashSet<string> knownProjects,
        Dictionary<string,string> direct)
    {
        RequireObject(root);
        if(root.GetProperty("version").GetInt32() is not (3 or 4))throw Invalid();
        var project=root.GetProperty("project");
        // Only the safe identity and framework/dependency names. No restore
        // paths, sources, package folders, logs, library files or credentials.
        if(project.GetProperty("restore").GetProperty("projectName").GetString()!=expectedProject)throw Invalid();
        var frameworks=new HashSet<string>(StringComparer.Ordinal);
        foreach(var framework in ObjectProperties(project.GetProperty("frameworks")))
        {
            if(frameworks.Count>=MaxTargets||!TargetToken.IsMatch(framework.Name)||framework.Name.Contains('/')||
                !frameworks.Add(framework.Name))throw Invalid();
            RequireObject(framework.Value);
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(framework.Value.TryGetProperty("dependencies",out var dependencies))
                foreach(var dependency in ObjectProperties(dependencies))
                {
                    if(names.Count>=MaxDependencies||!ValidName(dependency.Name)||!names.Add(dependency.Name)||
                        dependency.Value.GetProperty("target").GetString()!="Package")throw Invalid();
                }
            if(!names.SetEquals(direct.Keys))throw Invalid();
        }
        if(frameworks.Count==0)throw Invalid();

        var libraries=new Dictionary<string,Library>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in ObjectProperties(root.GetProperty("libraries")))
        {
            if(libraries.Count>=MaxTotalNodes)throw Invalid();
            var parsed=ReadLibrary(entry,knownProjects);
            if(!libraries.TryAdd(entry.Name,parsed))throw Invalid();
        }
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var represented=new HashSet<string>(StringComparer.Ordinal);
        var targetNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result=new List<TargetRow>();int totalNodes=0,totalEdges=0;
        foreach(var target in ObjectProperties(root.GetProperty("targets")))
        {
            if(result.Count>=MaxTargets||!TargetToken.IsMatch(target.Name)||!targetNames.Add(target.Name))throw Invalid();
            var framework=target.Name.Split('/')[0];
            if(!frameworks.Contains(framework))throw Invalid();
            represented.Add(framework);
            var nodes=new Dictionary<string,Node>(StringComparer.OrdinalIgnoreCase);
            var entries=new List<(JsonProperty Property,Node Node)>();
            foreach(var entry in ObjectProperties(target.Value))
            {
                if(nodes.Count>=MaxNodes||++totalNodes>MaxTotalNodes)throw Invalid();
                var parsed=ReadLibrary(entry,knownProjects);
                if(!libraries.TryGetValue(entry.Name,out var library)||library!=parsed)throw Invalid();
                used.Add(entry.Name);
                var isDirect=direct.TryGetValue(parsed.Name,out var version);
                if(isDirect&&(parsed.Kind!="PACKAGE"||parsed.Version!=version))throw Invalid();
                var node=new Node(parsed.Name,parsed.Version,parsed.Kind,isDirect);
                if(!nodes.TryAdd(node.Name,node))throw Invalid();
                entries.Add((entry,node));
            }
            if(direct.Keys.Any(name=>!nodes.ContainsKey(name)))throw Invalid();
            var edges=new List<Edge>();
            foreach(var (entry,node) in entries)
            {
                if(!entry.Value.TryGetProperty("dependencies",out var dependencies))continue;
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var dependency in ObjectProperties(dependencies))
                {
                    // The dependency name is the graph link. Do not publish or
                    // interpret the version constraint; only the observed node.
                    if(seen.Count>=MaxDependencies||!ValidName(dependency.Name)||!seen.Add(dependency.Name)||
                        dependency.Value.ValueKind!=JsonValueKind.String||!nodes.TryGetValue(dependency.Name,out var destination)||
                        node.Name==destination.Name||++totalEdges>MaxEdges)throw Invalid();
                    edges.Add(new(node.Name,node.Version,destination.Name,destination.Version));
                }
            }
            EnsureAcyclic(nodes.Values,edges);
            result.Add(new(target.Name,Array.AsReadOnly(nodes.Values.OrderBy(x=>x.Name,StringComparer.Ordinal).ToArray()),
                Array.AsReadOnly(edges.OrderBy(x=>x.FromName,StringComparer.Ordinal).ThenBy(x=>x.ToName,StringComparer.Ordinal).ToArray())));
        }
        if(result.Count==0||!represented.SetEquals(frameworks)||!used.SetEquals(libraries.Keys))throw Invalid();
        return result.OrderBy(x=>x.Target,StringComparer.Ordinal).ToArray();
    }

    private static Library ReadLibrary(JsonProperty property,HashSet<string> knownProjects)
    {
        var pieces=property.Name.Split('/');
        if(pieces.Length!=2||!ValidName(pieces[0])||pieces[1].Length>80||!VersionToken.IsMatch(pieces[1]))throw Invalid();
        var type=property.Value.GetProperty("type").GetString();
        if(type=="package")return new(pieces[0],pieces[1],"PACKAGE");
        if(type=="project"&&knownProjects.Contains(pieces[0]))return new(pieces[0],pieces[1],"PROJECT");
        throw Invalid();
    }

    private static void EnsureAcyclic(IEnumerable<Node> nodes,List<Edge> edges)
    {
        var incoming=nodes.ToDictionary(x=>x.Name,_=>0,StringComparer.Ordinal);
        var outgoing=edges.ToLookup(x=>x.FromName,x=>x.ToName,StringComparer.Ordinal);
        foreach(var edge in edges)incoming[edge.ToName]++;
        var queue=new Queue<string>(incoming.Where(x=>x.Value==0).Select(x=>x.Key));int count=0;
        while(queue.TryDequeue(out var name))
        {
            count++;
            foreach(var successor in outgoing[name])if(--incoming[successor]==0)queue.Enqueue(successor);
        }
        if(count!=incoming.Count)throw Invalid();
    }
    private static bool ValidName(string name)=>name.Length is >0 and <=128&&NameToken.IsMatch(name);
    private static void RequireObject(JsonElement element){if(element.ValueKind!=JsonValueKind.Object)throw Invalid();}
    private static JsonElement.ObjectEnumerator ObjectProperties(JsonElement element){RequireObject(element);return element.EnumerateObject();}
    private static InvalidDataException Invalid()=>new("Metadados de grafo local indisponiveis ou inseguros.");
}
