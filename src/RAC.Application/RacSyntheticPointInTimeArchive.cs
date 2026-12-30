using System.Text.Json;
using static RAC.Application.RacPointInTimeSnapshot;

namespace RAC.Application;

/// <summary>
/// Portable, canonical archive of a fictional temporal dataset's declared metadata.
/// Reopening reproduces only the exact captured lineage at the selected cutoff.
/// No dataset payloads, source authentication, independent custody or runtime activation.
/// </summary>
public static class RacSyntheticPointInTimeArchive
{
    private const string Schema="RAC_SYNTHETIC_POINT_IN_TIME_ARCHIVE_V1";
    private const int MaxBytes=8*1024*1024;
    private sealed record Envelope(string Schema,string SnapshotSha256,
        DataContract Contract,DateTimeOffset CutoffUtc,IReadOnlyList<Revision> EligibleRevisions);

    public sealed class ArchivedSnapshot
    {
        internal ArchivedSnapshot(DataContract contract,IReadOnlyList<Revision> revisions,Snapshot view)
        {
            Contract=contract;
            EligibleRevisions=revisions;
            View=view;
        }
        public DataContract Contract { get; }
        public IReadOnlyList<Revision> EligibleRevisions { get; }
        public Snapshot View { get; }
    }

    public static ArchivedSnapshot Create(DataContract contract,IReadOnlyList<Revision> revisions,DateTimeOffset cutoff)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(revisions);
        if(!Demo(contract.DatasetId)||!Demo(contract.SchemaId)||!Demo(contract.SourceId)||
            contract.RequiredKeys is null||contract.RequiredKeys.Count is <1 or >250||revisions.Count>5000)
            throw new ArgumentException("Bounded fictional temporal declaration required.");
        var keys=contract.RequiredKeys.ToArray();
        if(keys.Length is <1 or >250||keys.Any(key=>!Demo(key)))
            throw new ArgumentException("Invalid fictional required key.");
        var canonical=contract with
        {
            RequiredKeys=Array.AsReadOnly(keys.Order(StringComparer.Ordinal).ToArray())
        };
        var input=revisions.ToArray();
        // Delegate coverage, bounds, chronology and predecessor validation to the existing replay.
        var view=Build(canonical,input,cutoff);
        var eligible=input.Where(x=>x.CapturedUtc<=view.CutoffUtc)
            .Select(x=>x with
            {
                EffectiveUtc=x.EffectiveUtc.ToUniversalTime(),
                PublishedUtc=x.PublishedUtc.ToUniversalTime(),
                CapturedUtc=x.CapturedUtc.ToUniversalTime()
            }).OrderBy(x=>x.Key,StringComparer.Ordinal).ThenBy(x=>x.Version).ToArray();
        return new(canonical,Array.AsReadOnly(eligible),view);
    }

    /// <summary>Writes only to a new empty destination owned by the caller.</summary>
    public static void Write(Stream output,ArchivedSnapshot archive)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(archive);
        if(!output.CanWrite||!output.CanSeek||output.Length!=0||output.Position!=0)
            throw new ArgumentException("An empty seekable fictional archive destination is required.",nameof(output));
        var payload=Encode(archive);
        if(payload.Length>MaxBytes)
            throw new InvalidDataException("Fictional archive exceeds the size limit.");
        output.Write(payload);
    }

    /// <summary>Consumes the caller's stream without modifying it or inferring an identity.</summary>
    public static ArchivedSnapshot Read(Stream input,string expectedSnapshotSha256)
    {
        ArgumentNullException.ThrowIfNull(input);
        if(!Digest(expectedSnapshotSha256))
            throw new ArgumentException("Expected fictional snapshot identity is required.",nameof(expectedSnapshotSha256));
        using var buffer=new MemoryStream();
        var chunk=new byte[8192];
        int count;
        while((count=input.Read(chunk,0,chunk.Length))!=0)
        {
            if(buffer.Length+count>MaxBytes)
                throw new InvalidDataException("Fictional archive exceeds the size limit.");
            buffer.Write(chunk,0,count);
        }
        var payload=buffer.ToArray();
        try
        {
            var envelope=JsonSerializer.Deserialize<Envelope>(payload);
            if(envelope is null||envelope.Schema!=Schema||envelope.Contract is null||envelope.EligibleRevisions is null)
                throw new InvalidDataException("Unknown or incomplete fictional temporal archive.");
            var result=Create(envelope.Contract,envelope.EligibleRevisions,envelope.CutoffUtc);
            if(result.View.SnapshotSha256!=expectedSnapshotSha256||envelope.SnapshotSha256!=expectedSnapshotSha256||
                !payload.AsSpan().SequenceEqual(Encode(result)))
                throw new InvalidDataException("Fictional archive does not match its canonical snapshot identity.");
            return result;
        }
        catch(JsonException ex)
        {
            throw new InvalidDataException("Unreadable fictional temporal archive.",ex);
        }
        catch(ArgumentException ex)
        {
            throw new InvalidDataException("Invalid fictional temporal declaration.",ex);
        }
    }

    private static byte[] Encode(ArchivedSnapshot archive)=>
        JsonSerializer.SerializeToUtf8Bytes(new Envelope(Schema,archive.View.SnapshotSha256,
            archive.Contract,archive.View.CutoffUtc,archive.EligibleRevisions));
    private static bool Demo(string? value)=>value is {Length:>5 and <=96}&&value.StartsWith("demo-",StringComparison.Ordinal)&&
        value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
    private static bool Digest(string? value)=>value is {Length:64}&&
        value.All(c=>c is >='0' and <='9' or >='A' and <='F');
}