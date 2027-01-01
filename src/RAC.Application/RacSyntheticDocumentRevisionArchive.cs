using System.Text.Json;
using Entry=RAC.Application.RacSyntheticDocumentRevisionReview.Entry;
using Report=RAC.Application.RacSyntheticDocumentRevisionReview.Report;

namespace RAC.Application;

/// <summary>Immutable, portable archive of fictional document declarations.
/// Caller controls local streams and storage. Reopen verifies consistency, not authenticity.</summary>
public static class RacSyntheticDocumentRevisionArchive
{
    private const string Schema="RAC_SYNTHETIC_DOCUMENT_ARCHIVE_V1";
    private const int MaxEntries=1000,MaxBytes=1024*1024;
    private sealed record Envelope(string Schema,string EvidenceSha256,IReadOnlyList<Entry> Entries);

    public sealed class Snapshot
    {
        internal Snapshot(IReadOnlyList<Entry> entries,Report review) { Entries=entries;Review=review; }
        public IReadOnlyList<Entry> Entries {get;}
        public Report Review {get;}
    }

    public static Snapshot Create(IReadOnlyList<Entry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if(entries.Count is <1 or >MaxEntries)throw new ArgumentException("Invalid fictional archive size.");
        var copy=entries.ToArray();
        var review=RacSyntheticDocumentRevisionReview.Review("SYNTHETIC_ONLY",copy);
        return new(Array.AsReadOnly(copy.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray()),review);
    }

    /// <summary>Identical delivery is idempotent; a repeated identity cannot overwrite its prior declaration.</summary>
    public static Snapshot Append(Snapshot snapshot,IReadOnlyList<Entry> incoming)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(incoming);
        if(incoming.Count>MaxEntries)throw new ArgumentException("Fictional archive batch exceeds limit.");
        var rows=snapshot.Entries.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        foreach(var entry in incoming)
        {
            if(entry is null||entry.Id is null)throw new ArgumentException("Missing fictional declaration.");
            if(rows.TryGetValue(entry.Id,out var prior))
            {
                if(prior!=entry)throw new ArgumentException("Fictional declaration identity already exists with different content.");
            }
            else
            {
                rows.Add(entry.Id,entry);
                if(rows.Count>MaxEntries)throw new ArgumentException("Fictional archive exceeds limit.");
            }
        }
        return Create(rows.Values.ToArray());
    }

    public static void Write(Stream output,Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(snapshot);
        if(!output.CanWrite||!output.CanSeek||output.Position!=0||output.Length!=0)
            throw new ArgumentException("Use a new empty seekable fictional archive destination.",nameof(output));
        var payload=Encode(snapshot);
        if(payload.Length>MaxBytes)throw new InvalidDataException("Fictional archive exceeds size limit.");
        output.Write(payload);
    }

    public static Snapshot Read(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var output=new MemoryStream();
        var chunk=new byte[8192];int count;
        while((count=input.Read(chunk,0,chunk.Length))>0)
        {
            if(output.Length+count>MaxBytes)throw new InvalidDataException("Fictional archive exceeds size limit.");
            output.Write(chunk,0,count);
        }
        var payload=output.ToArray();
        try
        {
            var envelope=JsonSerializer.Deserialize<Envelope>(payload);
            if(envelope is null||envelope.Schema!=Schema||envelope.Entries is null)
                throw new InvalidDataException("Unknown or incomplete fictional archive.");
            var snapshot=Create(envelope.Entries);
            if(snapshot.Review.EvidenceSha256!=envelope.EvidenceSha256||!payload.AsSpan().SequenceEqual(Encode(snapshot)))
                throw new InvalidDataException("Fictional archive differs from its canonical declarations.");
            return snapshot;
        }
        catch(JsonException ex){throw new InvalidDataException("Unreadable fictional archive.",ex);}
        catch(ArgumentException ex){throw new InvalidDataException("Invalid fictional archive declarations.",ex);}
    }

    private static byte[] Encode(Snapshot snapshot)=>
        JsonSerializer.SerializeToUtf8Bytes(new Envelope(Schema,snapshot.Review.EvidenceSha256,snapshot.Entries));
}
