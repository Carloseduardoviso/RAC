using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

/// <summary>Read-only observation of explicitly selected local managed bytes.
/// Metadata and caller-supplied hash matches are not proof of build provenance,
/// an image, deployed database, runtime, independent acceptance or authority.</summary>
public static class MasterManagedArtifactReceipt
{
    private const int MaxBytes=64*1024*1024;
    private const string Hash62="8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0";
    private const string Hash63="E6EB30D2839708C16A1A4D3BD3B65E2B4B2449ECDA9605174A4CD2A15B2D866B";
    private const string Hash64="CC549D4B81554852273F257E749E0B1C15F503A0C1EC5E96D3E2BD3462BB77DF";
    public sealed record Input(string Path,string ExpectedSha256);
    public sealed record Artifact(string AssemblyName,string InformationalVersion,string Sha256);
    public sealed record Receipt(string SourceCommit,IReadOnlyList<Artifact> Artifacts,int MigrationCount,
        string Schema62Sha256,string Schema63Sha256,string Schema64Sha256)
    {
        public int SchemaVersion=>2;
        public string Status=>"MANAGED_ARTIFACT_METADATA_OBSERVED";
        public bool ArtifactProvenanceVerified=>false;
        public bool ContainerIdentityVerified=>false;
        public bool RuntimeIntegrationVerified=>false;
        public bool DatabaseSchemaVerified=>false;
        public bool ReleaseAccepted=>false;
        public bool DeploymentAuthorized=>false;
        public bool ExecutionAuthorized=>false;
        public bool TradingAuthorized=>false;
    }
    private static InvalidDataException Invalid()=>new("Selected managed artifact metadata or digest does not match.");

    public static Receipt Command(string[] args)
    {
        if(args is null||args.Length!=15||args[0]!="recibo-artefatos-gerenciados"||args[1]!="--commit"||
           args[3]!="--api"||args[6]!="--web"||args[9]!="--infrastructure"||args[12]!="--application")
            throw new ArgumentException("Select the exact commit and four explicit local artifact paths and SHA-256 digests.");
        return Inspect(args[2],new(args[4],args[5]),new(args[7],args[8]),new(args[10],args[11]),new(args[13],args[14]));
    }

    public static Receipt Inspect(string commit,Input api,Input web,Input infrastructure,Input application)
    {
        if(commit is null||!Regex.IsMatch(commit,@"\A[a-f0-9]{40}\z")||commit.All(c=>c=='0'))
            throw new ArgumentException("Exact nonzero lowercase source commit required.");
        var artifacts=new List<Artifact>(4);
        string[]? migrations=null;
        // Fixed component order and expected identity; no discovery or traversal of unselected files.
        foreach(var (name,input) in new[]{("RAC.Api",api),("RAC.Web",web),("RAC.Infrastructure",infrastructure),("RAC.Application",application)})
        {
            try
            {
                var bytes=ReadLocal(input,name);
                var digest=Convert.ToHexString(SHA256.HashData(bytes));
                if(digest!=input.ExpectedSha256)throw Invalid();
                using var stream=new MemoryStream(bytes,writable:false);
                using var pe=new PEReader(stream);
                if(!pe.HasMetadata)throw Invalid();
                var reader=pe.GetMetadataReader();
                if(!reader.IsAssembly)throw Invalid();
                var definition=reader.GetAssemblyDefinition();
                if(reader.GetString(definition.Name)!=name)throw Invalid();
                var versions=StringAttributes(reader,definition.GetCustomAttributes(),
                    "System.Reflection","AssemblyInformationalVersionAttribute",["System.Runtime","System.Private.CoreLib","mscorlib"]);
                if(versions.Length!=1||!Regex.IsMatch(versions[0],@"\A[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}\+"+commit+@"\z"))
                    throw Invalid();
                if(name=="RAC.Infrastructure")migrations=ReadMigrations(reader);
                artifacts.Add(new(name,versions[0],digest));
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or BadImageFormatException or
                ArgumentException or InvalidOperationException or NotSupportedException or OverflowException or System.Security.SecurityException)
            {
                // Do not echo selected paths, raw strings, parse failures or partial receipts.
                throw Invalid();
            }
        }
        if(migrations is null||migrations.Length!=64||migrations.Distinct(StringComparer.Ordinal).Count()!=64||
            migrations[62]!="20261227000000_OrganizationDemandEvaluationEvidence"||
            migrations[63]!="20270102000000_TaskLifecycleHistory")throw Invalid();
        var h62=InventoryHash(migrations[..62]);var h63=InventoryHash(migrations[..63]);var h64=InventoryHash(migrations);
        if(h62!=Hash62||h63!=Hash63||h64!=Hash64)throw Invalid();
        return new(commit,Array.AsReadOnly(artifacts.ToArray()),migrations.Length,h62,h63,h64);
    }

    private static byte[] ReadLocal(Input input,string name)
    {
        if(input is null||input.Path is null||input.ExpectedSha256 is null||
            !Regex.IsMatch(input.ExpectedSha256,@"\A[A-F0-9]{64}\z")||
            !Path.IsPathFullyQualified(input.Path)||input.Path.StartsWith(@"\\",StringComparison.Ordinal)||
            input.Path.StartsWith("//",StringComparison.Ordinal))throw Invalid();
        var path=Path.GetFullPath(input.Path);
        if(Path.GetFileName(path)!=name+".dll"||new DriveInfo(Path.GetPathRoot(path)!).DriveType==DriveType.Network)
            throw Invalid();
        // Do not follow local links/reparse points to unselected artifacts.
        for(string? current=path;current is not null;current=Path.GetDirectoryName(current))
            if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw Invalid();
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length is <1 or >MaxBytes)throw Invalid();
        var bytes=new byte[(int)file.Length];
        file.ReadExactly(bytes);
        if(file.ReadByte()!=-1)throw Invalid();
        return bytes;
    }

    private static string[] ReadMigrations(MetadataReader reader)
    {
        var ids=new List<string>();
        foreach(var handle in reader.TypeDefinitions)
        {
            var type=reader.GetTypeDefinition(handle);
            var attributes=StringAttributes(reader,type.GetCustomAttributes(),
                "Microsoft.EntityFrameworkCore.Migrations","MigrationAttribute",["Microsoft.EntityFrameworkCore.Relational"]);
            if(attributes.Length==0)continue;
            if(attributes.Length!=1||reader.GetString(type.Namespace)!="RAC.Infrastructure.Migrations")throw Invalid();
            ids.Add(attributes[0]);
            if(ids.Count>64)throw Invalid();
        }
        return ids.Order(StringComparer.Ordinal).ToArray();
    }

    private static string[] StringAttributes(MetadataReader reader,CustomAttributeHandleCollection handles,
        string ns,string name,string[] assemblies)
    {
        var values=new List<string>();
        foreach(var handle in handles)
        {
            var attribute=reader.GetCustomAttribute(handle);
            if(attribute.Constructor.Kind!=HandleKind.MemberReference)continue;
            var member=reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
            if(reader.GetString(member.Name)!=".ctor"||member.Parent.Kind!=HandleKind.TypeReference)continue;
            var type=reader.GetTypeReference((TypeReferenceHandle)member.Parent);
            if(reader.GetString(type.Namespace)!=ns||reader.GetString(type.Name)!=name)continue;
            if(type.ResolutionScope.Kind!=HandleKind.AssemblyReference||
                !assemblies.Contains(reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name),StringComparer.Ordinal))
                throw Invalid();
            var value=reader.GetBlobReader(attribute.Value);
            if(value.ReadUInt16()!=1)throw Invalid();
            var text=value.ReadSerializedString();
            if(text is null||text.Length>256||value.RemainingBytes!=2||value.ReadUInt16()!=0)throw Invalid();
            values.Add(text);
        }
        return values.ToArray();
    }
    private static string InventoryHash(IEnumerable<string> ids)=>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",ids))));
}
