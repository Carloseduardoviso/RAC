using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Descriptive graph exercise over explicitly declared fictional components.
/// It neither discovers a real system nor changes its architecture.</summary>
public static class RacSyntheticComponentGraph
{
    public sealed record Edge(string Source,string Target);
    public sealed record Duplicate(Edge Edge,int Occurrences);
    public sealed record Report(int UniqueEdgeCount,IReadOnlyList<Duplicate> Duplicates,
        IReadOnlyList<IReadOnlyList<string>> CyclicGroups,string EvidenceSha256)
    {
        public bool RuntimeInspected=>false;
        public bool ChangesAuthorized=>false;
    }
    public static Report Analyze(string mode,IReadOnlyList<string> nodes,IReadOnlyList<Edge> edges)
    {
        if(mode!="SYNTHETIC_ONLY"||nodes is null||edges is null||
            nodes.Count is <1 or >100||edges.Count>10000)
            throw new ArgumentException("Bounded fictional declarations required.");
        var names=nodes.Order(StringComparer.Ordinal).ToArray();
        if(names.Any(x=>!DemoId(x))||names.Distinct(StringComparer.Ordinal).Count()!=names.Length)
            throw new ArgumentException("Invalid or duplicate fictional component.");
        var indices=names.Select((name,i)=>(name,i)).ToDictionary(x=>x.name,x=>x.i,StringComparer.Ordinal);
        if(edges.Any(e=>e is null||!DemoId(e.Source)||!DemoId(e.Target)||
            !indices.ContainsKey(e.Source)||!indices.ContainsKey(e.Target)))
            throw new ArgumentException("Edge endpoints must be declared fictional components.");
        var groups=edges.GroupBy(e=>e).Select(g=>new Duplicate(g.Key,g.Count()))
            .OrderBy(g=>g.Edge.Source,StringComparer.Ordinal).ThenBy(g=>g.Edge.Target,StringComparer.Ordinal).ToArray();
        int n=names.Length;
        var reach=new bool[n,n];
        foreach(var g in groups)reach[indices[g.Edge.Source],indices[g.Edge.Target]]=true;
        for(int k=0;k<n;k++)for(int i=0;i<n;i++)
            if(reach[i,k])for(int j=0;j<n;j++)reach[i,j]|=reach[k,j];
        var assigned=new bool[n];
        var cycles=new List<IReadOnlyList<string>>();
        for(int i=0;i<n;i++)
        {
            if(assigned[i]||!reach[i,i])continue;
            var members=new List<string>();
            for(int j=i;j<n;j++)if(reach[i,j]&&reach[j,i])
            {assigned[j]=true;members.Add(names[j]);}
            cycles.Add(Array.AsReadOnly(members.ToArray()));
        }
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_COMPONENT_GRAPH_V1",Nodes=names,Declarations=groups})));
        return new(groups.Length,Array.AsReadOnly(groups.Where(g=>g.Occurrences>1).ToArray()),
            Array.AsReadOnly(cycles.ToArray()),digest);
    }
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&
        s.StartsWith("demo-",StringComparison.Ordinal)&&s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
