using System.Security.Cryptography;
using System.Text.Json;
using Edge=RAC.MasterCli.MasterArchitectureGuard.Edge;

namespace RAC.MasterCli;

/// <summary>Advisory dependency reachability of the existing pinned literal graph.
/// An alternative path does not prove a direct project reference can be removed.</summary>
public static class MasterProjectGraphImpact
{
    public sealed record ProjectImpact(string Project,IReadOnlyList<string> DirectDependencies,
        IReadOnlyList<string> IndirectDependencies,IReadOnlyList<string> DirectDependents,
        IReadOnlyList<string> IndirectDependents,bool Isolated);
    public sealed record Report(string CommitId,string Status,bool AnalysisComplete,
        string? GraphSha256,string? EvidenceSha256,IReadOnlyList<ProjectImpact> Projects,
        IReadOnlyList<IReadOnlyList<string>> CyclicGroups,IReadOnlyList<Edge> AlternativePathReferences)
    {
        public bool RuntimeImpactVerified=>false;
        public bool EvaluatedBuildGraphVerified=>false;
        public bool ChangesAuthorized=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Command(string root,string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length!=3||args[0]!="impacto-grafo-projetos"||args[1]!="--commit")
            throw new ArgumentException("Use impacto-grafo-projetos --commit <sha40>.");
        return Analyze(MasterProjectGraph.Query(root,args[2]));
    }

    public static Report Analyze(MasterProjectGraph.Report graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Report Incomplete()=>new(graph.CommitId,"INCOMPLETE_LITERAL_IMPACT",false,null,null,[],[],[]);
        if(!graph.CommitVerified||!graph.ProjectDiscoveryComplete||!graph.LiteralGraphCompliant||
            graph.Status!="LITERAL_GRAPH"||graph.Project is not null||graph.GraphSha256 is null||
            graph.Nodes is null||graph.Edges is null||graph.Nodes.Count is <1 or >100||
            graph.Edges.Count>10_000||graph.Nodes.Any(string.IsNullOrWhiteSpace))
            return Incomplete();
        var names=graph.Nodes.Order(StringComparer.Ordinal).ToArray();
        if(names.Distinct(StringComparer.Ordinal).Count()!=names.Length)return Incomplete();
        var idx=names.Select((name,i)=>(name,i)).ToDictionary(x=>x.name,x=>x.i,StringComparer.Ordinal);
        if(graph.Edges.Any(e=>e is null||!idx.ContainsKey(e.Source)||!idx.ContainsKey(e.Target)))
            return Incomplete();
        var edges=graph.Edges.Distinct().OrderBy(e=>e.Source,StringComparer.Ordinal)
            .ThenBy(e=>e.Target,StringComparer.Ordinal).ToArray();
        int n=names.Length;
        var direct=new bool[n,n];
        foreach(var e in edges)direct[idx[e.Source],idx[e.Target]]=true;
        var reach=(bool[,])direct.Clone();
        for(int k=0;k<n;k++)for(int i=0;i<n;i++)
            if(reach[i,k])for(int j=0;j<n;j++)reach[i,j]|=reach[k,j];

        var projects=new ProjectImpact[n];
        var assigned=new bool[n];
        var cycles=new List<IReadOnlyList<string>>();
        for(int i=0;i<n;i++)
        {
            var dependencies=Select(j=>direct[i,j]);
            var dependents=Select(j=>direct[j,i]);
            projects[i]=new(names[i],dependencies,Select(j=>j!=i&&reach[i,j]&&!direct[i,j]),
                dependents,Select(j=>j!=i&&reach[j,i]&&!direct[j,i]),
                dependencies.Count==0&&dependents.Count==0);
            if(!assigned[i]&&reach[i,i])
            {
                var members=new List<string>();
                for(int j=i;j<n;j++)
                    if(reach[i,j]&&reach[j,i]){assigned[j]=true;members.Add(names[j]);}
                cycles.Add(members.AsReadOnly());
            }
        }
        // Acyclic reachability is sufficient for this advisory observation.
        // With a cycle, a path might revisit the excluded direct edge; omit candidates.
        var alternatives=cycles.Count==0?edges.Where(e=>
        {
            int a=idx[e.Source],b=idx[e.Target];
            return Enumerable.Range(0,n).Any(j=>j!=b&&direct[a,j]&&reach[j,b]);
        }).ToArray():[];
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_LITERAL_PROJECT_IMPACT_V1",graph.CommitId,graph.GraphSha256,
            Projects=projects,CyclicGroups=cycles,AlternativePathReferences=alternatives
        })));
        return new(graph.CommitId,"LITERAL_IMPACT_ONLY",true,graph.GraphSha256,digest,
            Array.AsReadOnly(projects),cycles.AsReadOnly(),Array.AsReadOnly(alternatives));

        IReadOnlyList<string> Select(Func<int,bool> match)=>
            Array.AsReadOnly(Enumerable.Range(0,n).Where(match).Select(i=>names[i]).ToArray());
    }
}
