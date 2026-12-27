using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;

namespace RAC.MasterCli;

/// <summary>
/// Tool-only offline adapter to the exact inspected SDK NuGet archive reader.
/// Does not verify certificates, trust, signatures, source or extracted files.
/// No untrusted package assembly is loaded.
/// </summary>
internal sealed class MasterPinnedNuGetContentHash:IDisposable
{
    private static readonly IReadOnlyDictionary<string,string> Pins=new Dictionary<string,string>(StringComparer.Ordinal)
    {
        ["NuGet.Packaging"]="634860396D6941BEB5B007FF0E467E3817B4582DD8E7A15AB089FA6AEC66375C",
        ["NuGet.Common"]="537A15963CF134FC30E1314007CB276778309BEB7672D4735D32FA8B022536B5",
        ["NuGet.Versioning"]="ADDA58969D521BA89CBD47C3C1DE03198403B23D7FFDE9C98EDF41BE197001BA",
        ["NuGet.Configuration"]="B4696A39A890BBEFEECB01099EEDF990D3E108E7AD7D2D57D8CDF4C296DD06F6",
        ["NuGet.Frameworks"]="CB7AA8739F1E2FB4DB7F021F89DC1951E8476E521A9679CBC2CF575524A2BF23"
    };
    private sealed class PinnedContext(Dictionary<string,byte[]> bytes):AssemblyLoadContext(true)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if(name.Name is not string simple)throw new FileLoadException();
            if(bytes.TryGetValue(simple,out var data))
            {
                using var stream=new MemoryStream(data,false);
                return LoadFromStream(stream);
            }
            // Only managed runtime framework dependencies may resolve normally.
            if(simple=="mscorlib"||simple=="netstandard"||simple=="System"||
                simple.StartsWith("System.",StringComparison.Ordinal))return null;
            throw new FileLoadException();
        }
    }
    private readonly PinnedContext _context;
    private readonly ConstructorInfo _constructor;
    private readonly MethodInfo _contentHash;
    private readonly MethodInfo _isSigned;

    private MasterPinnedNuGetContentHash(PinnedContext context,Type reader)
    {
        _context=context;
        _constructor=reader.GetConstructor([typeof(Stream),typeof(bool)])??throw new FileLoadException();
        _contentHash=reader.GetMethod("GetContentHash",[typeof(CancellationToken),typeof(Func<string>)])
            ??throw new FileLoadException();
        _isSigned=reader.GetMethod("IsSignedAsync",[typeof(CancellationToken)])??throw new FileLoadException();
    }

    internal static MasterPinnedNuGetContentHash? Open()
    {
        PinnedContext? context=null;
        try
        {
            var root=Path.Combine(AppContext.BaseDirectory,"RacNuGetVerifier");
            if(!MasterArchitectureGuard.SafeRoot(root))return null;
            var verified=new Dictionary<string,byte[]>(StringComparer.Ordinal);
            foreach(var pin in Pins)
            {
                var path=Path.Combine(root,pin.Key+".dll");
                var attributes=File.GetAttributes(path);
                if((attributes&(FileAttributes.ReparsePoint|FileAttributes.Device|FileAttributes.Directory|FileAttributes.Offline))!=0)
                    return null;
                using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                if(stream.Length is <=0 or >4*1024*1024)return null;
                // Load only the exact bytes hashed, avoiding a second file open
                // or fallback to another SDK/package assembly on the load path.
                var data=new byte[checked((int)stream.Length)];
                stream.ReadExactly(data);
                if(stream.ReadByte()!=-1||!MasterArchitectureGuard.SafeRoot(root)||
                    !CryptographicOperations.FixedTimeEquals(SHA256.HashData(data),Convert.FromHexString(pin.Value)))
                    return null;
                verified.Add(pin.Key,data);
            }
            context=new PinnedContext(verified);
            var assembly=context.LoadFromAssemblyName(new AssemblyName("NuGet.Packaging"));
            if(AssemblyLoadContext.GetLoadContext(assembly)!=context||assembly.GetName().Version!=new Version(7,9,0,0))
                throw new FileLoadException();
            var reader=assembly.GetType("NuGet.Packaging.PackageArchiveReader",true)!;
            return new MasterPinnedNuGetContentHash(context,reader);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or
            InvalidOperationException or BadImageFormatException or TypeLoadException or MissingMemberException or ReflectionTypeLoadException or CryptographicException)
        {
            context?.Unload();return null;
        }
    }

    internal bool TryCalculate(Stream stream,out string? hash,out bool signatureEntryObserved)
    {
        hash=null;signatureEntryObserved=false;
        try
        {
            stream.Position=0;
            using var reader=(IDisposable)_constructor.Invoke([stream,true]);
            // Supplying null forbids using a cached unsigned hash callback.
            // NuGet recomputes signed-package content excluding signature
            // metadata, and unsigned content from the complete file stream.
            hash=(string?)_contentHash.Invoke(reader,[CancellationToken.None,null]);
            signatureEntryObserved=((Task<bool>)_isSigned.Invoke(reader,[CancellationToken.None])!).GetAwaiter().GetResult();
            return hash is not null;
        }
        catch(Exception ex) when(ex is TargetInvocationException or IOException or UnauthorizedAccessException or
            InvalidOperationException or NotSupportedException or ArgumentException or TypeLoadException or MissingMemberException or CryptographicException)
        {hash=null;signatureEntryObserved=false;return false;}
    }

    public void Dispose()=>_context.Unload();
}