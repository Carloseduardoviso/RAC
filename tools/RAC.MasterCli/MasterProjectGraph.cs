using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.MasterCli;

/// <summary>Consultative literal ProjectReference graph from a pinned local Git
/// commit. Only project/solution metadata is materialized; the existing stage
/// 34 architecture guard remains the only XML parser/policy evaluator.</summary>
public static class MasterProjectGraph
{
    public sealed record Report(string CommitId,bool CommitVerified,string Status,
        bool ProjectDiscoveryComplete,bool LiteralGraphCompliant,string? GraphSha256,string? Project,
        IReadOnlyList<string> Nodes,IReadOnlyList<MasterArchitectureGuard.Edge> Edges,IReadOnlyList<string> Findings)
    {
        public bool EvaluatedBuildGraphVerified=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Command(string root,string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length is not (3 or 5)||args[0]!="grafo-projetos"||args[1]!="--commit"||
            (args.Length==5&&args[3]!="--projeto"))
            throw new ArgumentException("Use grafo-projetos --commit <sha40> [--projeto <projeto conhecido>].");
        return Query(root,args[2],args.Length==5?args[4]:null);
    }

    public static Report Query(string root,string commit,string? project=null)
    {
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        return Query(root,commit,project,budget.Token);
    }

    internal static Report Query(string root,string commit,string? project,CancellationToken token,
        MasterPinnedGitMetadata? reader=null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if(!MasterPinnedGitMetadata.IsObjectId(commit))
            throw new ArgumentException("Commit literal SHA-1 completo em minusculas obrigatorio.");
        var known=MasterArchitectureGuard.KnownProjects();
        if(project is not null&&!known.Contains(project,StringComparer.Ordinal))
            throw new ArgumentException("Projeto canonico conhecido obrigatorio.");
        root=Path.GetFullPath(root);
        if(!MasterArchitectureGuard.SafeRoot(root))
            throw new InvalidDataException("Raiz local insegura.");

        var git=reader??new MasterPinnedGitMetadata(root,token);
        git.VerifyCommit(commit);
        Report Incomplete(string finding)=>new(commit,true,"INCOMPLETE_METADATA",false,false,null,project,[],[],[finding]);

        MasterPinnedGitMetadata.Projection projection;
        try{projection=git.Read(commit,known);}
        catch(Exception error) when(error is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
        {return Incomplete("COMMIT_METADATA_INCOMPLETE");}

        // Only this GUID-owned scratch directory is populated and removed. No
        // git checkout, file from a dirty worktree, or source code is opened.
        var temporary=Path.GetFullPath(Path.GetTempPath());
        if(!MasterArchitectureGuard.SafeRoot(temporary)||MasterPinnedGitMetadata.Within(root,temporary))
            return Incomplete("UNSAFE_TEMP_ROOT");
        var scratch=Directory.CreateTempSubdirectory("rac-project-graph-"+Guid.NewGuid().ToString("N")+"-");
        var ownedFiles=new List<string>();
        var ownedDirectories=new HashSet<string>(StringComparer.Ordinal){scratch.FullName};
        try
        {
            if(!MasterArchitectureGuard.SafeRoot(scratch.FullName))
                return Incomplete("UNSAFE_TEMP_ROOT");
            foreach(var pair in projection.Blobs)
                Write(pair.Key,pair.Value);
            // Build extension presence is meaningful to the existing guard,
            // but those blobs are never retrieved or executed.
            foreach(var extension in projection.Extensions)
                Write(extension,[]);
            token.ThrowIfCancellationRequested();
            var graph=MasterArchitectureGuard.Inspect(scratch.FullName);
            token.ThrowIfCancellationRequested();
            if(!graph.ProjectDiscoveryComplete||graph.Findings.Any(x=>x.StartsWith("UNCLASSIFIED_PROJECT:",StringComparison.Ordinal)))
                return Incomplete("PROJECT_DISCOVERY_INCOMPLETE");

            var nodes=known.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            var edges=graph.Edges.ToArray();
            var findings=graph.Findings.ToArray();
            var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_LITERAL_PROJECT_GRAPH_V1",CommitId=commit,Nodes=nodes,Edges=edges,
                graph.ProjectDiscoveryComplete,graph.LiteralGraphCompliant,Findings=findings,
                EvaluatedBuildGraphVerified=false,DeploymentAuthorized=false,TradingAuthorized=false
            })));
            if(project is not null)
            {
                edges=edges.Where(e=>e.Source==project||e.Target==project).ToArray();
                nodes=edges.SelectMany(e=>new[]{e.Source,e.Target}).Append(project)
                    .Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            }
            return new(commit,true,graph.LiteralGraphCompliant?"LITERAL_GRAPH":"LITERAL_GRAPH_LIMITED",
                true,graph.LiteralGraphCompliant,digest,project,Array.AsReadOnly(nodes),Array.AsReadOnly(edges),Array.AsReadOnly(findings));
        }
        catch(Exception error) when(error is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
        {return Incomplete("PROJECT_METADATA_UNAVAILABLE");}
        finally
        {
            // Directory.CreateTempSubdirectory created a fresh private name;
            // all content written here has an exact bounded relative allowlist.
            // Refuse to traverse a replaced root.
            if(!MasterArchitectureGuard.SafeRoot(scratch.FullName))
                throw new InvalidDataException("Diretorio temporario alterado; limpeza interrompida.");
            // Delete only the files and directories this query created, never
            // recursively remove unexpected entries.
            foreach(var file in ownedFiles)
            {
                if(!MasterArchitectureGuard.SafeRoot(Path.GetDirectoryName(file)!)||
                    (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Metadado temporario alterado.");
                File.Delete(file);
            }
            foreach(var directory in ownedDirectories.OrderByDescending(x=>x.Length))
            {
                if(!MasterArchitectureGuard.SafeRoot(directory))
                    throw new InvalidDataException("Diretorio temporario alterado.");
                Directory.Delete(directory,false);
            }
        }

        void Write(string relative,byte[] data)
        {
            var full=Path.GetFullPath(Path.Combine(scratch.FullName,relative));
            if(!MasterPinnedGitMetadata.Within(scratch.FullName,full))
                throw new InvalidDataException("Metadado fora do escopo.");
            var parent=Path.GetDirectoryName(full)!;
            CreateOwnedDirectory(parent);
            if(!MasterArchitectureGuard.SafeRoot(parent))
                throw new InvalidDataException("Diretorio temporario inseguro.");
            using var stream=File.Open(full,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            ownedFiles.Add(full);
            stream.Write(data);
        }
        void CreateOwnedDirectory(string directory)
        {
            if(ownedDirectories.Contains(directory))return;
            if(!MasterPinnedGitMetadata.Within(scratch.FullName,directory)||
                Directory.Exists(directory)||File.Exists(directory))
                throw new InvalidDataException("Diretorio temporario nao previsto.");
            CreateOwnedDirectory(Path.GetDirectoryName(directory)!);
            Directory.CreateDirectory(directory);
            ownedDirectories.Add(directory);
        }
    }
}
