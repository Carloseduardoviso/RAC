using System.Security.Cryptography;
using System.Text.Json;
using Edge=RAC.Application.RacSyntheticComponentGraph.Edge;
using Graph=RAC.Application.RacSyntheticComponentGraph.Report;
using Registry=RAC.Application.RacSyntheticDataContractRegistry.Registry;

namespace RAC.Application;

/// <summary>Offline joins of declared fictional component edges and contract revision history.
/// A declared transition chain is not runtime compatibility, a deployment plan or authority.</summary>
public static class RacSyntheticComponentContractReview
{
    public sealed record Binding(Edge Edge,string ContractId,int FromVersion,int ToVersion);
    public sealed record Row(Edge Edge,Binding? Declaration,string Status,int? BreakingTransitions,
        IReadOnlyList<string> TransitionDigests);
    public sealed record Report(Graph Graph,string RegistryEvidenceSha256,IReadOnlyList<Row> Rows,string EvidenceSha256)
    {
        public bool RuntimeInspected=>false;
        public bool ChangesAuthorized=>false;
        public bool DeploymentAuthorized=>false;
        public string Scope=>"SYNTHETIC_ONLY";
    }

    public static Report Build(string mode,IReadOnlyList<string> nodes,IReadOnlyList<Edge> edges,
        Registry registry,IReadOnlyList<Binding> bindings)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(bindings);
        if(edges.Count>10000||bindings.Count>10000)
            throw new ArgumentException("Bounded fictional bindings required.");
        var declarations=edges.ToArray();
        var graph=RacSyntheticComponentGraph.Analyze(mode,nodes,declarations);
        var unique=declarations.Distinct().OrderBy(x=>x.Source,StringComparer.Ordinal)
            .ThenBy(x=>x.Target,StringComparer.Ordinal).ToArray();
        var declared=unique.ToHashSet();
        var map=new Dictionary<Edge,Binding>();
        foreach(var b in bindings)
        {
            if(b is null||b.Edge is null||!declared.Contains(b.Edge)||!Demo(b.ContractId)||
               b.FromVersion is <1 or >1_000_000||b.ToVersion<b.FromVersion||b.ToVersion>1_000_000||
               !map.TryAdd(b.Edge,b))
                throw new ArgumentException("Invalid, duplicate or out-of-scope fictional contract binding.");
        }
        var versions=registry.Contracts.Select(c=>(c.Id,c.Version)).ToHashSet();
        var transitions=registry.Transitions.ToDictionary(x=>(x.Id,x.FromVersion));
        var rows=unique.Select(edge=>
        {
            if(!map.TryGetValue(edge,out var binding))
                return new Row(edge,null,"BINDING_UNDECLARED",null,Array.Empty<string>());
            if(!versions.Contains((binding.ContractId,binding.FromVersion))||
               !versions.Contains((binding.ContractId,binding.ToVersion)))
                return new Row(edge,binding,"VERSION_UNAVAILABLE",null,Array.Empty<string>());
            if(binding.FromVersion==binding.ToVersion)
                return new Row(edge,binding,"SAME_DECLARATION",0,Array.Empty<string>());
            var history=Enumerable.Range(binding.FromVersion,binding.ToVersion-binding.FromVersion)
                .Select(v=>transitions[(binding.ContractId,v)].Comparison).ToArray();
            var breaking=history.Count(x=>!x.BackwardCompatible);
            return new Row(edge,binding,breaking==0?"DECLARED_CHAIN_COMPATIBLE":"DECLARED_CHAIN_HAS_BREAKING_CHANGE",
                breaking,Array.AsReadOnly(history.Select(x=>x.EvidenceSha256).ToArray()));
        }).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_COMPONENT_CONTRACT_REVIEW_V1",Graph=graph.EvidenceSha256,
            Registry=registry.EvidenceSha256,Rows=rows
        })));
        return new(graph,registry.EvidenceSha256,Array.AsReadOnly(rows),digest);
    }

    private static bool Demo(string? value)=>value is {Length:>5 and <=80}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
}