using Archive=RAC.Application.RacSyntheticUniversityCohortArchive;

namespace RAC.Application;

/// <summary>Standalone local fixture artifact utility (BCL only), in a caller-owned directory; no implicit latest version or operational storage.</summary>
public sealed class RacSyntheticUniversityCohortArchiveStore
{
    private const string Prefix="demo-university-cohort-report-";
    private const int MaxVersions=128;
    private readonly string directory;
    public sealed record CutoffVersions(string Status,IReadOnlyList<Archive.Snapshot> Versions)
    {
        public bool Conflict=>Versions.Count>1;
    }

    public RacSyntheticUniversityCohortArchiveStore(string existingDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(existingDirectory);
        directory=Path.GetFullPath(existingDirectory);
        if(!Directory.Exists(directory))throw new DirectoryNotFoundException("Fictional archive directory is unavailable.");
    }

    public string Save(Stream export)
    {
        var snapshot=Archive.Read(export);
        var identity=snapshot.ArchiveSha256;
        var destination=PathFor(identity);
        if(File.Exists(destination)){_=Load(identity);return identity;}
        if(VersionFiles().Length>=MaxVersions)throw new InvalidDataException("Fictional archive version limit reached.");
        var temporary=Path.Combine(directory,"demo-university-cohort-pending-"+Guid.NewGuid().ToString("N")+".tmp");
        bool owned=false;
        try
        {
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                owned=true;Archive.Write(output,snapshot);output.Flush(flushToDisk:true);
            }
            using(var input=File.OpenRead(temporary))_=Archive.Read(input,identity);
            try{File.Move(temporary,destination);owned=false;}
            catch(IOException) when(File.Exists(destination)){_=Load(identity);}
            return identity;
        }
        finally{if(owned)File.Delete(temporary);}
    }

    public Archive.Snapshot Query(string identity,DateTimeOffset cutoff)
    {
        if(cutoff==default)throw new ArgumentException("Explicit fictional report cutoff required.",nameof(cutoff));
        var result=Load(identity);
        if(result.AsOf!=cutoff.ToUniversalTime())throw new ArgumentException("Requested fictional report cutoff differs.");
        return result;
    }

    public CutoffVersions QueryAtCutoff(DateTimeOffset cutoff)
    {
        if(cutoff==default)throw new ArgumentException("Explicit fictional report cutoff required.",nameof(cutoff));
        var rows=VersionFiles().Select(file=>Load(Path.GetFileNameWithoutExtension(file)[Prefix.Length..]))
            .Where(x=>x.AsOf==cutoff.ToUniversalTime()).OrderBy(x=>x.ArchiveSha256,StringComparer.Ordinal).ToArray();
        return new(rows.Length==0?"NO_REPORT_AT_CUTOFF":rows.Length==1?"SINGLE_REPORT_AT_CUTOFF":
            "MULTIPLE_DOCUMENT_VERSIONS_AT_CUTOFF",Array.AsReadOnly(rows));
    }

    private string[] VersionFiles()
    {
        var files=Directory.EnumerateFiles(directory,Prefix+"*.json",SearchOption.TopDirectoryOnly)
            .Take(MaxVersions+1).ToArray();
        if(files.Length>MaxVersions)throw new InvalidDataException("Fictional archive version limit exceeded.");
        return files;
    }

    private Archive.Snapshot Load(string identity)
    {
        using var input=new FileStream(PathFor(identity),FileMode.Open,FileAccess.Read,FileShare.Read);
        return Archive.Read(input,identity);
    }

    private string PathFor(string identity)
    {
        if(identity is not {Length:64}||!identity.All(c=>c is >='A' and <='F' or >='0' and <='9'))
            throw new ArgumentException("Invalid fictional archive identity.",nameof(identity));
        return Path.Combine(directory,Prefix+identity+".json");
    }
}