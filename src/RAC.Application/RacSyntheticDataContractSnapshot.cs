using System.Text.Json;
using static RAC.Application.RacSyntheticDataContractComparison;
using Registry = RAC.Application.RacSyntheticDataContractRegistry.Registry;

namespace RAC.Application;

/// <summary>Portable canonical local snapshot of a fictional registry.
/// The caller controls the stream and its lifetime. The digest detects accidental changes,
/// not source authenticity; no runtime schema is selected or activated.</summary>
public static class RacSyntheticDataContractSnapshot
{
    private const string Schema="RAC_SYNTHETIC_CONTRACT_SNAPSHOT_V1";
    private const int MaxBytes=24*1024*1024;
    private sealed record Envelope(string Schema,string EvidenceSha256,IReadOnlyList<Contract> Contracts);

    public static void Write(Stream output,Registry registry)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(registry);
        var payload=Encode(registry);
        if(payload.Length>MaxBytes)
            throw new InvalidDataException("Fictional snapshot exceeds the size limit.");
        output.Write(payload);
    }

    public static Registry Read(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var buffer=new MemoryStream();
        byte[] chunk=new byte[8192];
        int count;
        while((count=input.Read(chunk,0,chunk.Length))!=0)
        {
            if(buffer.Length+count>MaxBytes)
                throw new InvalidDataException("Fictional snapshot exceeds the size limit.");
            buffer.Write(chunk,0,count);
        }
        var payload=buffer.ToArray();
        try
        {
            var envelope=JsonSerializer.Deserialize<Envelope>(payload);
            if(envelope is null||envelope.Schema!=Schema||envelope.Contracts is null)
                throw new InvalidDataException("Unknown or incomplete fictional snapshot.");
            var registry=RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",envelope.Contracts);
            if(registry.EvidenceSha256!=envelope.EvidenceSha256||!payload.AsSpan().SequenceEqual(Encode(registry)))
                throw new InvalidDataException("Fictional snapshot is inconsistent with the canonical registry.");
            return registry;
        }
        catch(JsonException ex)
        {
            throw new InvalidDataException("Incomplete or unreadable fictional snapshot.",ex);
        }
        catch(ArgumentException ex)
        {
            throw new InvalidDataException("Invalid fictional contract history.",ex);
        }
    }

    private static byte[] Encode(Registry registry)=>
        JsonSerializer.SerializeToUtf8Bytes(new Envelope(Schema,registry.EvidenceSha256,registry.Contracts));
}
