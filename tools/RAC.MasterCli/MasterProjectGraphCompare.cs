namespace RAC.MasterCli;

/// <summary>Read-only comparison of complete literal graphs at two pinned commits.
/// The result describes direct edge changes, not ancestry or runtime impact.</summary>
public static class MasterProjectGraphCompare
{
    public sealed record Report(string BaseCommit,string TargetCommit,string Status,bool ComparisonComplete,
        string? BaseGraphSha256,string? TargetGraphSha256,
        IReadOnlyList<MasterArchitectureGuard.Edge> AddedEdges,
        IReadOnlyList<MasterArchitectureGuard.Edge> RemovedEdges,
        IReadOnlyList<string> AffectedProjects)
    {
        public bool AncestryVerified=>false;
        public bool RuntimeImpactVerified=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Command(string root,string[] args)
    {
        var (baseCommit,targetCommit)=ParseArguments(args);
        return Query(root,baseCommit,targetCommit);
    }

    internal static (string Base,string Target) ParseArguments(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length!=5||args[0]!="comparar-grafo-projetos"||args[1]!="--base"||args[3]!="--alvo")
            throw new ArgumentException("Use comparar-grafo-projetos --base <sha40> --alvo <sha40>.");
        ValidateCommits(args[2],args[4]);
        return (args[2],args[4]);
    }

    public static Report Query(string root,string baseCommit,string targetCommit)
    {
        // Validate both before touching anything on disk.
        ValidateCommits(baseCommit,targetCommit);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Report Incomplete()=>new(baseCommit,targetCommit,"INCOMPLETE_COMPARISON",false,null,null,[],[],[]);
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            root=Path.GetFullPath(root);
            if(!MasterArchitectureGuard.SafeRoot(root))return Incomplete();
            // Both projections share one deadline and one aggregate output cap.
            var reader=new MasterPinnedGitMetadata(root,budget.Token);
            var left=MasterProjectGraph.Query(root,baseCommit,null,budget.Token,reader);
            if(!Complete(left))return Incomplete();
            var right=baseCommit==targetCommit?left:MasterProjectGraph.Query(root,targetCommit,null,budget.Token,reader);
            if(!Complete(right))return Incomplete();
            budget.Token.ThrowIfCancellationRequested();
            // Current policy maps a fixed set of projects. Unknown/missing nodes
            // cannot be interpreted as additions or removals by this comparison.
            if(!left.Nodes.SequenceEqual(right.Nodes,StringComparer.Ordinal))return Incomplete();
            var added=Sort(right.Edges.Except(left.Edges));
            var removed=Sort(left.Edges.Except(right.Edges));
            var affected=added.Concat(removed).SelectMany(edge=>new[]{edge.Source,edge.Target})
                .Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            budget.Token.ThrowIfCancellationRequested();
            return new(baseCommit,targetCommit,affected.Length==0?"UNCHANGED_LITERAL_GRAPH":"CHANGED_LITERAL_GRAPH",
                true,left.GraphSha256,right.GraphSha256,Array.AsReadOnly(added),Array.AsReadOnly(removed),
                Array.AsReadOnly(affected));
        }
        catch(Exception error) when(error is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
        {
            return Incomplete();
        }
    }

    private static void ValidateCommits(string baseCommit,string targetCommit)
    {
        if(!MasterPinnedGitMetadata.IsObjectId(baseCommit)||!MasterPinnedGitMetadata.IsObjectId(targetCommit))
            throw new ArgumentException("Dois commits literais SHA-1 completos em minusculas obrigatorios.");
    }

    private static bool Complete(MasterProjectGraph.Report report)=>
        report.CommitVerified&&report.ProjectDiscoveryComplete&&report.LiteralGraphCompliant&&
        report.Status=="LITERAL_GRAPH"&&report.GraphSha256 is not null;

    private static MasterArchitectureGuard.Edge[] Sort(IEnumerable<MasterArchitectureGuard.Edge> edges)=>
        edges.OrderBy(edge=>edge.Source,StringComparer.Ordinal).ThenBy(edge=>edge.Target,StringComparer.Ordinal).ToArray();
}