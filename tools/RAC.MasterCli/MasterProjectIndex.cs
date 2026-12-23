using System.Text.Json;

namespace RAC.MasterCli;

/// <summary>A disposable, non-operational, one-snapshot technical index.
/// Stored bytes are never trusted as evidence: every successful query
/// compares them against a fresh projection of the exact pinned Git commit.</summary>
public static class MasterProjectIndex
{
    private const int MaximumBytes=256*1024;
    private const string Schema="RAC_PROJECT_INDEX_V1";
    private const string RebuildCommand="reconstruir-indice-projetos";
    private const string ReadCommand="consultar-indice-projetos";

    public sealed record Report(string CommitId,string Status,bool Changed,bool GitSourceVerified,
        string? GraphSha256,IReadOnlyList<string> Nodes,IReadOnlyList<MasterArchitectureGuard.Edge> Edges)
    {
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
        public bool EvaluatedBuildGraphVerified=>false;
    }

    internal static (bool Rebuild,string Commit) ParseArguments(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length!=3||args[0] is not (RebuildCommand or ReadCommand)||args[1]!="--commit")
            throw new ArgumentException("Use consultar-indice-projetos ou reconstruir-indice-projetos --commit <sha40>.");
        ValidateCommit(args[2]);
        return (args[0]==RebuildCommand,args[2]);
    }

    public static Report Command(string root,string[] args)
    {
        var (rebuild,commit)=ParseArguments(args);
        return rebuild?Rebuild(root,commit):Read(root,commit);
    }

    public static Report Read(string root,string commit)=>Execute(root,commit,false);
    public static Report Rebuild(string root,string commit)=>Execute(root,commit,true);

    private static Report Execute(string root,string commit,bool rebuild)
    {
        ValidateCommit(commit);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Report Unavailable()=>new(commit,"INDEX_UNAVAILABLE",false,false,null,[],[]);
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            root=Path.GetFullPath(root);
            if(!MasterArchitectureGuard.SafeRoot(root))return Unavailable();
            var obj=Path.Combine(root,"obj");
            var directory=Path.Combine(obj,"rac-brain-project-index");
            var file=Path.Combine(directory,"index.json");
            if(!CheckDirectory(obj,false)||!CheckDirectory(directory,false))
            {
                if(!rebuild)return Unavailable();
            }
            if(!rebuild)
            {
                // Reading an absent index never creates directories or lock files.
                var stored=ReadBytes(file);
                if(stored is null)return Unavailable();
                var graph=MasterProjectGraph.Query(root,commit,null,budget.Token);
                if(!Complete(graph))return Unavailable();
                var expected=Canonical(graph);
                budget.Token.ThrowIfCancellationRequested();
                return stored.AsSpan().SequenceEqual(expected)?Verified(graph,false):Unavailable();
            }

            // Verify the pinned source before changing any storage. Never
            // replace a valid prior index based on incomplete/nonliteral data.
            var source=MasterProjectGraph.Query(root,commit,null,budget.Token);
            if(!Complete(source))return Unavailable();
            var bytes=Canonical(source);
            budget.Token.ThrowIfCancellationRequested();
            CheckDirectory(obj,true);
            CheckDirectory(directory,true);
            var lockPath=Path.Combine(directory,"writer.lock");
            EnsureRegularOrMissing(lockPath);
            using var writer=File.Open(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            EnsureRegularOrMissing(lockPath);
            if(writer.Length!=0)return Unavailable();
            if(!MasterArchitectureGuard.SafeRoot(directory))return Unavailable();
            var previous=ReadBytes(file);
            if(previous is not null&&previous.AsSpan().SequenceEqual(bytes))
                return Verified(source,false);
            budget.Token.ThrowIfCancellationRequested();

            var temp=Path.Combine(directory,"index-"+Guid.NewGuid().ToString("N")+".tmp");
            var created=false;
            try
            {
                using(var stream=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    stream.Write(bytes);
                    stream.Flush(flushToDisk:true);
                }
                budget.Token.ThrowIfCancellationRequested();
                if(!MasterArchitectureGuard.SafeRoot(directory))
                    return Unavailable();
                EnsureRegularOrMissing(temp);
                EnsureRegularOrMissing(file);
                // Same-directory rename: readers see the prior or new snapshot,
                // never the intermediate bytes. This is not a power-loss guarantee.
                File.Move(temp,file,overwrite:true);
                created=false;
                return Verified(source,true);
            }
            finally
            {
                if(created&&MasterArchitectureGuard.SafeRoot(directory))
                {
                    EnsureRegularOrMissing(temp);
                    File.Delete(temp);
                }
            }
        }
        catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
        {
            return Unavailable();
        }
    }

    private static bool CheckDirectory(string path,bool create)
    {
        var attrs=Attributes(path);
        if(attrs is null)
        {
            if(!create)return false;
            if(!MasterArchitectureGuard.SafeRoot(Path.GetDirectoryName(path)!))
                throw new InvalidDataException("Diretorio do indice inseguro.");
            Directory.CreateDirectory(path);
        }
        if(!MasterArchitectureGuard.SafeRoot(path))
            throw new InvalidDataException("Diretorio do indice inseguro.");
        return true;
    }

    private static FileAttributes? Attributes(string path)
    {
        try{return File.GetAttributes(path);}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
    }

    private static void EnsureRegularOrMissing(string path)
    {
        if(!MasterArchitectureGuard.SafeRoot(Path.GetDirectoryName(path)!))
            throw new InvalidDataException("Diretorio do indice inseguro.");
        var attrs=Attributes(path);
        if(attrs.HasValue&&(attrs.Value&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.Device))!=0)
            throw new InvalidDataException("Arquivo do indice inseguro.");
    }

    private static byte[]? ReadBytes(string file)
    {
        EnsureRegularOrMissing(file);
        if(Attributes(file) is null)return null;
        using var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        EnsureRegularOrMissing(file);
        if(stream.Length is <=0 or >MaximumBytes)return null;
        var bytes=new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return stream.ReadByte()==-1?bytes:null;
    }

    private static byte[] Canonical(MasterProjectGraph.Report source)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema,source.CommitId,source.GraphSha256,source.Nodes,source.Edges
        });
        if(bytes.Length>MaximumBytes)throw new InvalidDataException("Indice excede limite.");
        return bytes;
    }

    private static bool Complete(MasterProjectGraph.Report source)=>
        source.CommitVerified&&source.ProjectDiscoveryComplete&&source.LiteralGraphCompliant&&
        source.Status=="LITERAL_GRAPH"&&source.GraphSha256 is not null;

    private static Report Verified(MasterProjectGraph.Report source,bool changed)=>
        new(source.CommitId,"INDEX_VERIFIED",changed,true,source.GraphSha256,source.Nodes,source.Edges);

    private static void ValidateCommit(string commit)
    {
        if(!MasterPinnedGitMetadata.IsObjectId(commit))
            throw new ArgumentException("Commit literal SHA-1 completo em minusculas obrigatorio.");
    }
}