using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

[assembly: InternalsVisibleTo("RAC.Tests")]

namespace RAC.MasterCli;

/// <summary>Compares bounded local cache archive bytes against SHA-512 claims
/// observed in one NuGet target graph. It does not authenticate a package,
/// restore artifact, publisher, license, vulnerability result or release.</summary>
public static class MasterCachePackageIntegrity
{
    private const int MaxPackages=256;
    private const long MaxArchiveBytes=64L*1024*1024,MaxTotalBytes=512L*1024*1024;
    private const string Schema="RAC_CACHE_ARCHIVE_MANIFEST_V1";
    public sealed record Package(string Name,string Version,bool DirectDeclared,string Sha512,long ArchiveBytes);
    public sealed record Report(string ComparisonCommit,bool ComparisonCommitVerified,string Project,string Status,
        bool CacheGraphObserved,string? GraphSha256,bool ArchiveComparisonComplete,bool ArchiveBytesMatchDeclaredSha512,
        string? ManifestSha256,int PackageCount,long ArchiveBytes,IReadOnlyList<Package> Packages)
    {
        public bool ArtifactCommitBindingVerified=>false;
        public bool PublisherAuthenticityVerified=>false;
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
        if(args is not ["inventario-pacotes-cache","--commit",_,"--project",_])
            throw new ArgumentException("Use inventario-pacotes-cache --commit <sha40> --project <known csproj>.");
        var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cache=string.IsNullOrWhiteSpace(home)?"":Path.Combine(home,".nuget","packages");
        return Query(root,args[2],args[4],cache);
    }

    // Cache root is injected only by the internal, trusted test seam. CLI
    // never accepts paths or reads NuGet packageFolders, sources or env overrides.
    internal static Report Query(string root,string commit,string project,string cacheRoot)
    {
        var (graph,claims)=MasterResolvedCacheGraph.QueryWithPackageClaims(root,commit,project);
        Report Refused(string status)=>new(commit,graph.ComparisonCommitVerified,project,status,graph.CacheGraphObserved,
            graph.ProjectionSha256,false,false,null,0,0,[]);
        if(!graph.CacheGraphObserved||!graph.DirectDeclarationsMatch||!graph.ComparisonCommitVerified||
            graph.ProjectionSha256 is null||claims is null)return Refused("CACHE_GRAPH_UNAVAILABLE");
        if(claims.Count==0)
            return new(commit,true,project,"CACHE_GRAPH_NO_PACKAGES",true,graph.ProjectionSha256,true,false,null,0,0,[]);
        if(claims.Count>MaxPackages)return Refused("CACHE_ARCHIVE_LIMIT_EXCEEDED");

        // Validate every claim before opening any file. Package/Version tokens
        // already passed the strict target-graph parser and are normalized
        // solely for the fixed, conventional NuGet cache directory structure.
        var candidates=new List<(MasterResolvedCacheGraph.PackageClaim Claim,string Relative,byte[] Hash)>();
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var claim in claims)
        {
            var id=claim.Name.ToLowerInvariant();var version=claim.Version.ToLowerInvariant();
            if(Reserved(id)||!TryHash(claim.Sha512,out var hash))return Refused("CACHE_HASH_CLAIMS_INVALID");
            var relative=id+"/"+version+"/"+id+"."+version+".nupkg";
            if(!paths.Add(relative))return Refused("CACHE_HASH_CLAIMS_INVALID");
            candidates.Add((claim,relative,hash));
        }

        var rows=new List<Package>();long total=0;
        try
        {
            if(!Path.IsPathFullyQualified(cacheRoot))return Refused("CACHE_ARCHIVE_UNAVAILABLE");
            cacheRoot=Path.GetFullPath(cacheRoot);
            if(!MasterArchitectureGuard.SafeRoot(cacheRoot))return Refused("CACHE_ARCHIVE_UNAVAILABLE");
            foreach(var candidate in candidates)
            {
                var path=Path.GetFullPath(Path.Combine(cacheRoot,candidate.Relative));
                if(!MasterPinnedGitMetadata.Within(cacheRoot,path)||!SafeArchive(path))
                    return Refused("CACHE_ARCHIVE_UNAVAILABLE");
                using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
                var length=stream.Length;
                if(length<=0)return Refused("CACHE_ARCHIVE_UNAVAILABLE");
                if(length>MaxArchiveBytes||length>MaxTotalBytes-total)return Refused("CACHE_ARCHIVE_LIMIT_EXCEEDED");

                using var hasher=IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
                var buffer=new byte[65536];long read=0;
                try
                {
                    for(int count;(count=stream.Read(buffer,0,buffer.Length))!=0;)
                    {
                        if(count>length-read)return Refused("CACHE_ARCHIVE_UNAVAILABLE");
                        hasher.AppendData(buffer,0,count);read+=count;
                    }
                    if(read!=length||stream.Length!=length||!SafeArchive(path))return Refused("CACHE_ARCHIVE_UNAVAILABLE");
                    if(!CryptographicOperations.FixedTimeEquals(candidate.Hash,hasher.GetHashAndReset()))
                        return Refused("CACHE_ARCHIVE_HASH_MISMATCH");
                }
                finally{Array.Clear(buffer);}
                total+=read;
                rows.Add(new(candidate.Claim.Name,candidate.Claim.Version,candidate.Claim.DirectDeclared,
                    candidate.Claim.Sha512!,read));
            }
            if(!MasterArchitectureGuard.SafeRoot(cacheRoot))return Refused("CACHE_ARCHIVE_UNAVAILABLE");
            var packages=rows.OrderBy(x=>x.Name,StringComparer.Ordinal).ThenBy(x=>x.Version,StringComparer.Ordinal).ToArray();
            var manifest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema,ComparisonCommit=commit,Project=project,GraphSha256=graph.ProjectionSha256,Packages=packages
            })));
            return new(commit,true,project,"CACHE_ARCHIVE_HASHES_MATCH",true,graph.ProjectionSha256,true,true,
                manifest,packages.Length,total,Array.AsReadOnly(packages));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or
            InvalidOperationException or CryptographicException)
        {return Refused("CACHE_ARCHIVE_UNAVAILABLE");}
    }

    private static bool SafeArchive(string path)
    {
        var parent=Path.GetDirectoryName(path);
        if(parent is null||!MasterArchitectureGuard.SafeRoot(parent))return false;
        var attributes=File.GetAttributes(path);
        return (attributes&(FileAttributes.ReparsePoint|FileAttributes.Device|FileAttributes.Directory|FileAttributes.Offline))==0
            &&File.Exists(path);
    }

    private static bool Reserved(string name)
    {
        // Refuse legacy device aliases even on a non-Windows test host.
        var stem=name.Split('.')[0];
        return stem is "con" or "prn" or "aux" or "nul"||
            (stem.Length==4&&(stem.StartsWith("com",StringComparison.Ordinal)||stem.StartsWith("lpt",StringComparison.Ordinal))
                &&char.IsAsciiDigit(stem[3]));
    }

    private static bool TryHash(string? value,out byte[] hash)
    {
        hash=[];
        if(value is null||value.Length!=88)return false;
        var bytes=new byte[64];
        if(!Convert.TryFromBase64String(value,bytes,out var length)||length!=64||Convert.ToBase64String(bytes)!=value)
            return false;
        hash=bytes;return true;
    }
}
