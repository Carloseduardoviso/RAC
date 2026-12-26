using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

/// <summary>Advisory receipt for the exact, bounded blob delta of one local
/// commit with a single direct parent. No checkout or approval is implied.</summary>
public static class MasterChangeScopeReceipt
{
    private const int MaximumPaths=64;
    private const string Schema="RAC_LOCAL_GIT_SCOPE_RECEIPT_V1";
    private const string ToolsPrefix="tools/RAC.MasterCli/";
    private const string TestPrefix="tests/RAC.Tests/";
    private const string DocsPrefix="docs/";
    private static readonly Regex CodeFile=new(@"\A[A-Za-z][A-Za-z0-9_.-]{0,115}\.cs\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex DocumentFile=new(@"\AETAPA-34-[A-Z0-9][A-Z0-9-]{0,100}\.md\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    public sealed record Change(string Path,string Kind,string? BeforeBlob,string AfterBlob);
    public sealed record Report(string BaseCommit,string CandidateCommit,bool BaseCommitVerified,bool CandidateCommitVerified,
        bool DirectSingleParentVerified,string Status,bool ScopeMatches,string? DeltaSha256,string? RollbackReference,
        int ChangedCount,IReadOnlyList<Change> Changes)
    {
        public bool WorkingTreeIsolationVerified=>false;
        public bool HumanApprovalVerified=>false;
        public bool CiQualityVerified=>false;
        public bool RollbackRehearsed=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Command(string root,string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length<7||args.Length>5+2*MaximumPaths||args.Length%2!=1||
            args[0]!="recibo-escopo-git"||args[1]!="--base"||args[3]!="--candidate")
            throw InvalidSelector();
        var paths=new string[(args.Length-5)/2];
        for(int i=5;i<args.Length;i+=2)
        {
            if(args[i]!="--path")throw InvalidSelector();
            paths[(i-5)/2]=args[i+1];
        }
        return Query(root,args[2],args[4],paths);
    }

    public static Report Query(string root,string baseline,string candidate,IReadOnlyList<string> declaredPaths)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if(!MasterPinnedGitMetadata.IsObjectId(baseline)||!MasterPinnedGitMetadata.IsObjectId(candidate)||
           !baseline.Any(c=>c!='0')||!candidate.Any(c=>c!='0')||
           declaredPaths is null||declaredPaths.Count is <1 or >MaximumPaths)
            throw InvalidSelector();
        var paths=new HashSet<string>(StringComparer.Ordinal);
        var aliases=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var path in declaredPaths)
            if(!AllowedPath(path)||!paths.Add(path)||!aliases.Add(path))throw InvalidSelector();

        bool baseVerified=false,candidateVerified=false,parentVerified=false;
        Report Refused(string status)=>new(baseline,candidate,baseVerified,candidateVerified,parentVerified,status,false,null,null,0,[]);
        try
        {
            root=Path.GetFullPath(root);
            if(!MasterArchitectureGuard.SafeRoot(root))return Refused("GIT_METADATA_UNAVAILABLE");
            using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var ct=budget.Token;
            var reader=new MasterPinnedGitMetadata(root,ct);
            reader.VerifyCommit(baseline);baseVerified=true;
            reader.VerifyCommit(candidate);candidateVerified=true;
            parentVerified=baseline!=candidate&&reader.IsSingleDirectParent(candidate,baseline);
            if(!parentVerified)return Refused("GIT_PARENT_MISMATCH");
            MasterPinnedGitMetadata.ScopeTreeSnapshot before,after;
            try
            {
                before=reader.ReadScopeTree(baseline);
                after=reader.ReadScopeTree(candidate);
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or OperationCanceledException or
                UnauthorizedAccessException or System.Text.DecoderFallbackException)
            {return Refused("GIT_TREE_UNAVAILABLE");}

            var changes=new List<Change>();
            foreach(var path in before.Files.Keys.Union(after.Files.Keys,StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                before.Files.TryGetValue(path,out var oldEntry);after.Files.TryGetValue(path,out var newEntry);
                if(oldEntry==newEntry)continue;
                // Compare the entire tree delta, not a caller-filtered Git
                // command. Unannounced and unsupported changes never emit rows.
                if(!paths.Contains(path))return Refused("GIT_SCOPE_MISMATCH");
                if(newEntry is null||newEntry.Mode!="100644"||
                    (oldEntry is not null&&oldEntry.Mode!="100644"))
                    return Refused("GIT_UNSUPPORTED_CHANGE");
                if(changes.Count>=MaximumPaths)return Refused("GIT_SCOPE_MISMATCH");
                changes.Add(new(path,oldEntry is null?"ADDED":"MODIFIED",oldEntry?.ObjectId,newEntry.ObjectId));
            }
            if(changes.Count!=paths.Count)return Refused("GIT_SCOPE_MISMATCH");
            // A changed subtree identity must be explained by at least one
            // declared changed blob below it; never silently ignore tree-only
            // changes in an unrelated directory.
            foreach(var directory in before.Directories.Keys.Union(after.Directories.Keys,StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                before.Directories.TryGetValue(directory,out var oldTree);
                after.Directories.TryGetValue(directory,out var newTree);
                if(oldTree!=newTree&&!changes.Any(x=>x.Path.StartsWith(directory+"/",StringComparison.Ordinal)))
                    return Refused("GIT_TREE_UNAVAILABLE");
            }
            var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema,BaseCommit=baseline,CandidateCommit=candidate,Changes=changes
            })));
            return new(baseline,candidate,true,true,true,"LOCAL_GIT_SCOPE_MATCH",true,digest,baseline,changes.Count,
                Array.AsReadOnly(changes.ToArray()));
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or OperationCanceledException)
        {return Refused("GIT_METADATA_UNAVAILABLE");}
    }

    private static bool AllowedPath(string? path)
    {
        if(path is null||path.Length>200||path.Contains("..",StringComparison.Ordinal))return false;
        if(path.StartsWith(ToolsPrefix,StringComparison.Ordinal))
            return SafeCode(path[ToolsPrefix.Length..]);
        if(path.StartsWith(TestPrefix,StringComparison.Ordinal))
        {
            var name=path[TestPrefix.Length..];
            return name.StartsWith("Master",StringComparison.Ordinal)&&SafeCode(name);
        }
        return path.StartsWith(DocsPrefix,StringComparison.Ordinal)&&DocumentFile.IsMatch(path[DocsPrefix.Length..]);
    }

    private static bool SafeCode(string name)
    {
        if(!CodeFile.IsMatch(name))return false;
        var stem=name.Split('.')[0].ToLowerInvariant();
        return stem is not ("con" or "prn" or "aux" or "nul")&&
            !(stem.Length==4&&(stem.StartsWith("com",StringComparison.Ordinal)||stem.StartsWith("lpt",StringComparison.Ordinal))
                &&char.IsAsciiDigit(stem[3]));
    }

    private static ArgumentException InvalidSelector()=>new(
        "Use recibo-escopo-git --base <sha40> --candidate <sha40> --path <allowed literal path> [--path <allowed literal path> ...].");
}
