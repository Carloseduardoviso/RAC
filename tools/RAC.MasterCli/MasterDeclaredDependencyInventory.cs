using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace RAC.MasterCli;

/// <summary>Literal stable-version PackageReference declarations from a
/// pinned local Git commit; no restore, evaluated dependency graph, source
/// scan, external access, working-tree reads or writes.</summary>
public static class MasterDeclaredDependencyInventory
{
    private const string Schema="RAC_DECLARED_DEPENDENCY_INVENTORY_V1";
    private const int MaxDeclarationsPerProject=128;
    private const int MaxTotalDeclarations=1024;
    private static readonly Regex PackageToken=new(@"\A[A-Za-z0-9]+(?:[._-][A-Za-z0-9]+)*\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly Regex StableVersion=new(@"\A(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly HashSet<string> AssetTokens=new(["all","none","runtime","compile","native",
        "contentfiles","analyzers","build","buildtransitive","buildmultitargeting"],StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> AmbiguousConstructs=new(["Import","ImportGroup","UsingTask",
        "Target","Choose","ItemDefinitionGroup","Sdk","PackageVersion","GlobalPackageReference",
        "PackageDownload","ManagePackageVersionsCentrally","CentralPackageVersionOverrideEnabled",
        "CentralPackageTransitivePinningEnabled"],StringComparer.OrdinalIgnoreCase);
    public sealed record Package(string PackageId,string DeclaredVersion);
    public sealed record ProjectRow(string Project,bool InSolution,IReadOnlyList<Package> Packages);
    public sealed record Report(string CommitId,bool CommitVerified,string Status,bool DeclaredInventoryComplete,
        string? InventorySha256,int DirectDeclarationCount,IReadOnlyList<ProjectRow> Projects)
    {
        public bool ResolvedPackagesVerified=>false;
        public bool TransitiveDependenciesVerified=>false;
        public bool FreshnessVerified=>false;
        public bool PackageIntegrityVerified=>false;
        public bool VulnerabilitiesVerified=>false;
        public bool DeploymentAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Report Command(string root,string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if(args.Length!=3||args[0]!="inventario-dependencias-declaradas"||args[1]!="--commit")
            throw new ArgumentException("Use inventario-dependencias-declaradas --commit <sha40>.");
        return Query(root,args[2]);
    }

    public static Report Query(string root,string commit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if(!MasterPinnedGitMetadata.IsObjectId(commit))
            throw new ArgumentException("Commit literal SHA-1 completo em minusculas obrigatorio.");
        root=Path.GetFullPath(root);
        if(!MasterArchitectureGuard.SafeRoot(root))throw Unavailable();
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct=budget.Token;
        var known=MasterArchitectureGuard.KnownProjects();
        var git=new MasterPinnedGitMetadata(root,ct);
        git.VerifyCommit(commit);
        Report Incomplete()=>new(commit,true,"INCOMPLETE_METADATA",false,null,0,[]);
        try
        {
            // The allowlisted immutable Git projection acts as the isolated
            // memory copy. No checkout, obj assets or arbitrary paths.
            var projection=git.Read(commit,known);
            if(projection.Extensions.Length!=0)return Incomplete();
            var inSolution=SolutionPaths(projection.Blobs["RAC.slnx"],known);
            var projects=new List<ProjectRow>();int count=0;
            foreach(var path in known)
            {
                ct.ThrowIfCancellationRequested();
                var packages=ReadPackages(projection.Blobs[path]);
                count+=packages.Length;
                if(count>MaxTotalDeclarations)return Incomplete();
                projects.Add(new(path,inSolution.Contains(path),Array.AsReadOnly(packages)));
            }
            ct.ThrowIfCancellationRequested();
            var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
                Schema,CommitId=commit,Projects=projects,DirectDeclarationCount=count,
                ResolvedPackagesVerified=false,TransitiveDependenciesVerified=false,FreshnessVerified=false,
                PackageIntegrityVerified=false,VulnerabilitiesVerified=false,DeploymentAuthorized=false,TradingAuthorized=false
            })));
            ct.ThrowIfCancellationRequested();
            return new(commit,true,"LITERAL_DECLARED_INVENTORY",true,digest,count,Array.AsReadOnly(projects.ToArray()));
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or XmlException or OperationCanceledException or UnauthorizedAccessException)
        {return Incomplete();}
    }

    private static XDocument ParseXml(byte[] bytes)
    {
        if(bytes.Length is <1 or >ImprovementBoundedFile.MaximumBytes)throw Unavailable();
        using var stream=new MemoryStream(bytes,writable:false);
        using var reader=XmlReader.Create(stream,new XmlReaderSettings{
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=ImprovementBoundedFile.MaximumBytes
        });
        var doc=XDocument.Load(reader);
        if(doc.Root is null||doc.DescendantNodes().OfType<XProcessingInstruction>().Any())throw Unavailable();
        return doc;
    }

    private static HashSet<string> SolutionPaths(byte[] bytes,string[] known)
    {
        var doc=ParseXml(bytes);
        if(doc.Root!.Name!="Solution")throw Unavailable();
        var result=new HashSet<string>(StringComparer.Ordinal);
        foreach(var item in doc.Descendants().Where(x=>string.Equals(x.Name.LocalName,"Project",StringComparison.OrdinalIgnoreCase)))
        {
            var path=(string?)item.Attribute("Path");
            if(item.Name!="Project"||path is null||!known.Contains(path,StringComparer.Ordinal)||!result.Add(path))
                throw Unavailable();
        }
        if(result.Count==0)throw Unavailable();
        return result;
    }

    private static Package[] ReadPackages(byte[] bytes)
    {
        var doc=ParseXml(bytes);var root=doc.Root!;
        if(root.Name!="Project"||root.Attributes().Any(a=>a.Name!="Sdk")||
            (root.Attribute("Sdk") is { } sdk&&sdk.Value is not ("Microsoft.NET.Sdk" or "Microsoft.NET.Sdk.Web")))
            throw Unavailable();
        // No evaluation or inference from imports, overrides, conditions or
        // custom build constructs, even if the declared package list is empty.
        if(doc.Descendants().Any(x=>x.Name.Namespace!=XNamespace.None||AmbiguousConstructs.Contains(x.Name.LocalName)||
            x.Attributes().Any(a=>string.Equals(a.Name.LocalName,"Condition",StringComparison.OrdinalIgnoreCase))))
            throw Unavailable();
        var packages=new List<Package>();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in doc.Descendants().Where(x=>string.Equals(x.Name.LocalName,"PackageReference",StringComparison.OrdinalIgnoreCase)))
        {
            if(packages.Count>=MaxDeclarationsPerProject||item.Name!="PackageReference"||
                item.Parent?.Name!="ItemGroup"||item.Parent.Parent!=root||
                item.Attributes().Count()!=2||item.Attributes().Any(a=>a.Name!="Include"&&a.Name!="Version"))
                throw Unavailable();
            var id=(string?)item.Attribute("Include");var version=(string?)item.Attribute("Version");
            if(id is null||id.Length>128||!PackageToken.IsMatch(id)||version is null||version.Length>32||
                !StableVersion.IsMatch(version)||!names.Add(id))throw Unavailable();
            var metadata=new HashSet<string>(StringComparer.Ordinal);
            foreach(var child in item.Elements())
            {
                if(child.Name.LocalName is not ("PrivateAssets" or "IncludeAssets" or "ExcludeAssets")||
                    !metadata.Add(child.Name.LocalName)||child.HasAttributes||child.HasElements||
                    child.Value.Length is <1 or >256)
                    throw Unavailable();
                var tokens=child.Value.Split(';',StringSplitOptions.TrimEntries);
                if(tokens.Any(token=>!AssetTokens.Contains(token))||tokens.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=tokens.Length)
                    throw Unavailable();
            }
            if(item.Nodes().OfType<XText>().Any(text=>!string.IsNullOrWhiteSpace(text.Value)))throw Unavailable();
            packages.Add(new(id,version));
        }
        return packages.OrderBy(p=>p.PackageId,StringComparer.OrdinalIgnoreCase).ThenBy(p=>p.PackageId,StringComparer.Ordinal).ToArray();
    }

    private static InvalidDataException Unavailable()=>new("Metadados declarados indisponiveis ou inseguros.");
}
