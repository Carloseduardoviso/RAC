using RAC.Application;
using Archive=RAC.Application.RacSyntheticDocumentRevisionArchive;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;

namespace RAC.Infrastructure;

/// <summary>Explicit local fixture store, indexed by canonical snapshot digest.
/// No mutable head, overwrites, operational database, or automatic source acquisition.
/// Caller supplies and owns an existing isolated directory.</summary>
public sealed class RacSyntheticDocumentArchiveStore
{
    private readonly string directory;

    public RacSyntheticDocumentArchiveStore(string existingDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(existingDirectory);
        directory=Path.GetFullPath(existingDirectory);
        if(!Directory.Exists(directory))throw new DirectoryNotFoundException("Fictional archive directory is unavailable.");
    }

    public string Save(Archive.Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var identity=snapshot.Review.EvidenceSha256;
        var destination=PathFor(identity);
        if(File.Exists(destination))
        {
            _=Load(identity);
            return identity;
        }

        // Write a fresh sibling, close it, then publish without replacing an existing file.
        var temporary=Path.Combine(directory,"demo-pending-"+Guid.NewGuid().ToString("N")+".tmp");
        bool owned=false;
        try
        {
            using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                owned=true;
                Archive.Write(stream,snapshot);
                stream.Flush(flushToDisk:true);
            }
            using(var input=File.OpenRead(temporary))
                if(Archive.Read(input).Review.EvidenceSha256!=identity)
                    throw new InvalidDataException("Fictional pending snapshot differs from its identity.");
            try
            {
                File.Move(temporary,destination);
                owned=false;
            }
            catch(IOException) when(File.Exists(destination))
            {
                // Another writer may have published the same digest. Validate instead of overwriting.
                _=Load(identity);
            }
            return identity;
        }
        finally
        {
            if(owned)File.Delete(temporary);
        }
    }

    public Archive.Snapshot Load(string identity)
    {
        using var input=new FileStream(PathFor(identity),FileMode.Open,FileAccess.Read,FileShare.Read);
        var snapshot=Archive.Read(input);
        if(snapshot.Review.EvidenceSha256!=identity)
            throw new InvalidDataException("Fictional archive does not match the requested identity.");
        return snapshot;
    }

    public string Append(string priorIdentity,IReadOnlyList<Entry> incoming)=>
        Save(Archive.Append(Load(priorIdentity),incoming));

    public RacSyntheticDocumentArchiveQuery.Result Query(string identity,RacSyntheticDocumentArchiveQuery.Filter filter)=>
        RacSyntheticDocumentArchiveQuery.Search(Load(identity),filter);

    public RacSyntheticDocumentArchiveQuery.Difference Compare(string priorIdentity,string candidateIdentity)=>
        RacSyntheticDocumentArchiveQuery.Compare(Load(priorIdentity),Load(candidateIdentity));

    public RacSyntheticDocumentArchiveQuery.ComparisonReport DescribeComparison(string priorIdentity,string candidateIdentity)=>
        RacSyntheticDocumentArchiveQuery.DescribeComparison(Load(priorIdentity),Load(candidateIdentity));

    public void ExportComparisonJson(string priorIdentity,string candidateIdentity,Stream destination)=>
        RacSyntheticDocumentArchiveQuery.ExportComparisonJson(destination,Load(priorIdentity),Load(candidateIdentity));

    public RacSyntheticArchiveBrainProjection.Report ProjectBrain(string identity,RacSyntheticDocumentArchiveQuery.Filter filter,
        DateTimeOffset observedUtc,DateTimeOffset expiresUtc,DateTimeOffset asOf)=>
        RacSyntheticArchiveBrainProjection.Project(Load(identity),filter,observedUtc,expiresUtc,asOf);

    public void ExportBrainJson(string identity,Stream destination,RacSyntheticDocumentArchiveQuery.Filter filter,
        DateTimeOffset observedUtc,DateTimeOffset expiresUtc,DateTimeOffset asOf)=>
        RacSyntheticArchiveBrainProjection.ExportJson(destination,Load(identity),filter,observedUtc,expiresUtc,asOf);
    public RacCognitiveMemorySnapshot ConsolidateMemory(string identity,RacSyntheticDocumentArchiveQuery.Filter filter,
        DateTimeOffset observedUtc,DateTimeOffset expiresUtc,DateTimeOffset asOf)=>
        RacSyntheticArchiveMemoryConsolidation.Consolidate(Load(identity),filter,observedUtc,expiresUtc,asOf);
    public void ExportMemoryJson(string identity,Stream destination,RacSyntheticDocumentArchiveQuery.Filter filter,
        DateTimeOffset observedUtc,DateTimeOffset expiresUtc,DateTimeOffset asOf)=>
        RacSyntheticArchiveMemoryConsolidation.ExportJson(destination,Load(identity),filter,observedUtc,expiresUtc,asOf);
    private string PathFor(string identity)
    {
        if(identity is not {Length:64}||!identity.All(c=>c is >='A' and <='F' or >='0' and <='9'))
            throw new ArgumentException("Invalid fictional snapshot identity.",nameof(identity));
        return Path.Combine(directory,"demo-archive-"+identity+".json");
    }
}
