using Archive=RAC.Application.RacSyntheticIncidentLearningReportArchive;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;

namespace RAC.Infrastructure;

/// <summary>
/// Caller-owned local fixture directory; archives exact report exports by byte digest.
/// No mutable latest version, new review evaluation, or operational storage.
/// </summary>
public sealed class RacSyntheticIncidentLearningReportArchiveStore
{
    private readonly string directory;
    public RacSyntheticIncidentLearningReportArchiveStore(string existingDirectory)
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
        if(File.Exists(destination))
        {
            _=Load(identity);
            return identity;
        }
        var temporary=Path.Combine(directory,"demo-incident-pending-"+Guid.NewGuid().ToString("N")+".tmp");
        bool owned=false;
        try
        {
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                owned=true;
                Archive.Write(output,snapshot);
                output.Flush(flushToDisk:true);
            }
            using(var input=File.OpenRead(temporary))
                _=Archive.Read(input,identity);
            try
            {
                File.Move(temporary,destination);
                owned=false;
            }
            catch(IOException) when(File.Exists(destination))
            {
                _=Load(identity);
            }
            return identity;
        }
        finally
        {
            if(owned)File.Delete(temporary);
        }
    }

    public Archive.Snapshot Query(string identity,Window expectedPeriod,DateTimeOffset expectedCutoff)
    {
        ArgumentNullException.ThrowIfNull(expectedPeriod);
        var snapshot=Load(identity);
        if(snapshot.Report.Period!=expectedPeriod||snapshot.Report.ReviewAsOfUtc!=expectedCutoff.ToUniversalTime())
            throw new ArgumentException("Fictional report differs from the requested period or cutoff.");
        return snapshot;
    }

    public Archive.Comparison Compare(string priorIdentity,Window priorPeriod,DateTimeOffset priorCutoff,
        string candidateIdentity,Window candidatePeriod,DateTimeOffset candidateCutoff)
        =>Archive.Compare(Query(priorIdentity,priorPeriod,priorCutoff),Query(candidateIdentity,candidatePeriod,candidateCutoff));

    /// <summary>Reopens the two explicitly selected archives for a read-only fictional export.</summary>
    public void ExportComparisonJson(Stream destination,string priorIdentity,Window priorPeriod,DateTimeOffset priorCutoff,
        string candidateIdentity,Window candidatePeriod,DateTimeOffset candidateCutoff)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if(!destination.CanWrite||!destination.CanSeek||destination.Length!=0||destination.Position!=0)
            throw new ArgumentException("Use an empty fictional comparison destination.",nameof(destination));
        Archive.ExportComparisonJson(destination,Query(priorIdentity,priorPeriod,priorCutoff),
            Query(candidateIdentity,candidatePeriod,candidateCutoff));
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
        return Path.Combine(directory,"demo-incident-report-"+identity+".json");
    }
}