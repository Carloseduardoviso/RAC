using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;

namespace RAC.Infrastructure;

/// <summary>Bounded local custody journal. Authenticity depends on an independent HMAC key
/// and a retained external head. Checkpoint and journal are not a cross-file transaction.</summary>
public static class ResearchAbstentionCustodyJournal
{
    public const int MaximumEntries=4096;
    public const int MaximumJournalBytes=8*1024*1024;
    private static readonly byte[] Domain=Encoding.ASCII.GetBytes("RAC-RESEARCH-CUSTODY-V1\0");
    public sealed record Head(int Count,string Sha256);
    public sealed record Entry(int Sequence,string PreviousSha256,DateTimeOffset RecordedUtc,string SourceId,
        string InputSha256,string ReportSha256,string EnvelopeSha256,string SignatureSha256,
        long CheckpointVersion,string CheckpointSha256,bool VersionVerified,bool RegistryVerified,
        bool SignatureVerified,bool ReplayConsistent,string Reason)
    {
        public bool TradingAuthorized=>false;
    }
    private sealed record Frame(string PayloadBase64,string MacHex);
    public sealed record Receipt(Head Head,Entry Entry)
    {
        public bool TradingAuthorized=>false;
    }
    public static Head Genesis=>new(0,new string('0',64));

    public static void Initialize(string directory,byte[] journalKey)
    {
        ValidateKey(journalKey);
        using var guard=Lock(directory);
        Write(directory,[],false);
    }

    public static Head ReadHead(string directory,byte[] journalKey,Head externalHead)
    {
        ValidateKey(journalKey);
        using var guard=Lock(directory);
        return ReadLocked(directory,journalKey,externalHead).Head;
    }

    public static Receipt VerifyAndRecord(string journalDirectory,byte[] journalKey,Head externalHead,
        string checkpointDirectory,byte[] checkpointKey,ResearchAbstentionRegistryVersion.Checkpoint checkpointFloor,
        byte[] input,byte[] report,byte[] envelope,byte[] signature,string sourceId,string trustedEnvelopeSha256,DateTimeOffset now)
    {
        ValidateKey(journalKey);
        if (checkpointKey is null || CryptographicOperations.FixedTimeEquals(journalKey,checkpointKey))
            throw new ArgumentException("Dedicated independent journal key required.");
        if(input is null || input.Length>ResearchAbstentionAudit.MaximumBytes ||
            report is null || report.Length>ResearchAbstentionAuditVerification.MaximumReportBytes ||
            envelope is null || envelope.Length>ResearchAbstentionRegistryVersion.MaximumEnvelopeBytes ||
            signature is null || signature.Length>ResearchAbstentionAuditAttestation.MaximumSignatureBytes ||
            sourceId is not {Length:>=1 and <=64} || !sourceId.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.'))
            throw new InvalidDataException("Custody input outside limits.");
        // Snapshot the arrays so logged bytes are the same bytes passed to the verifier.
        input=input.ToArray(); report=report.ToArray(); envelope=envelope.ToArray(); signature=signature.ToArray();
        using var guard=Lock(journalDirectory);
        var state=ReadLocked(journalDirectory,journalKey,externalHead);
        if(state.Head.Count>=MaximumEntries || state.Bytes.Length>MaximumJournalBytes-4096 ||
            (state.LastUtc is DateTimeOffset previous && now<previous))
            throw new InvalidDataException("Journal capacity or clock violation.");
        var outcome=ResearchAbstentionCheckpointStore.VerifyAndAdvance(checkpointDirectory,checkpointKey,checkpointFloor,
            input,report,envelope,signature,sourceId,trustedEnvelopeSha256,now);
        var v=outcome.Verification;
        var entry=new Entry(state.Head.Count+1,state.Head.Sha256,now.ToUniversalTime(),sourceId,
            Hash(input),Hash(report),Hash(envelope),Hash(signature),outcome.PersistedCheckpoint.Version,
            outcome.PersistedCheckpoint.EnvelopeSha256,v.VersionVerified,v.RegistryVerified,v.SignatureVerified,v.ReplayConsistent,v.Reason);
        var payload=JsonSerializer.SerializeToUtf8Bytes(entry);
        var frame=JsonSerializer.SerializeToUtf8Bytes(new Frame(Convert.ToBase64String(payload),Convert.ToHexString(Tag(payload,journalKey))));
        byte[] next=[..state.Bytes,..frame,10];
        if(next.Length>MaximumJournalBytes)throw new InvalidDataException("Journal capacity exceeded.");
        Write(journalDirectory,next,true);
        return new(new Head(entry.Sequence,Hash(frame)),entry);
    }

    private static (Head Head,byte[] Bytes,DateTimeOffset? LastUtc) ReadLocked(string directory,byte[] key,Head floor)
    {
        if(floor is null || floor.Count<0 || floor.Count>MaximumEntries || !ValidHash(floor.Sha256) ||
            (floor.Count==0 && floor.Sha256!=Genesis.Sha256))throw new InvalidDataException("Invalid external head.");
        using var stream=new FileStream(Path.Combine(directory,"custody.jsonl"),FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>MaximumJournalBytes)throw new InvalidDataException("Journal too large.");
        byte[] bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1 || (bytes.Length>0 && bytes[^1]!=10))throw new InvalidDataException("Incomplete journal.");
        var head=Genesis;DateTimeOffset? last=null;bool floorSeen=floor.Count==0;
        int start=0;
        for(int i=0;i<bytes.Length;i++)
        {
            if(bytes[i]!=10)continue;
            if(i-start>4096 || i==start || head.Count>=MaximumEntries)throw new InvalidDataException("Invalid journal frame.");
            byte[] line=bytes[start..i];start=i+1;
            var frame=JsonSerializer.Deserialize<Frame>(line)??throw new InvalidDataException("Invalid journal frame.");
            if(!line.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(frame)) || !ValidHash(frame.MacHex))
                throw new InvalidDataException("Noncanonical journal frame.");
            var payload=Convert.FromBase64String(frame.PayloadBase64);
            if(!CryptographicOperations.FixedTimeEquals(Tag(payload,key),Convert.FromHexString(frame.MacHex)))
                throw new InvalidDataException("Journal authentication failed.");
            var entry=JsonSerializer.Deserialize<Entry>(payload)??throw new InvalidDataException("Invalid journal payload.");
            if(!payload.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(entry)) ||
                entry.Sequence!=head.Count+1 || entry.PreviousSha256!=head.Sha256 ||
                entry.RecordedUtc.Offset!=TimeSpan.Zero || (last is not null && entry.RecordedUtc<last.Value))
                throw new InvalidDataException("Journal chain invalid.");
            head=new(entry.Sequence,Hash(line));last=entry.RecordedUtc;
            if(head.Count==floor.Count)floorSeen=string.Equals(head.Sha256,floor.Sha256,StringComparison.OrdinalIgnoreCase);
        }
        if(!floorSeen)throw new InvalidDataException("Journal rollback or external head mismatch.");
        return(head,bytes,last);
    }

    private static string Hash(byte[] data)=>Convert.ToHexString(SHA256.HashData(data));
    private static bool ValidHash(string? value)=>value is {Length:64} && value.All(char.IsAsciiHexDigit);
    private static byte[] Tag(byte[] data,byte[] key)
    {
        byte[] payload=[..Domain,..data];
        return HMACSHA256.HashData(key,payload);
    }
    private static void ValidateKey(byte[] key)
    {
        if(key is null || key.Length!=32 || key.All(b=>b==0))throw new ArgumentException("Dedicated 32-byte journal key required.");
    }
    private static FileStream Lock(string directory)
    {
        if(!Directory.Exists(directory))throw new DirectoryNotFoundException();
        return new FileStream(Path.Combine(directory,"custody.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
    private static void Write(string directory,byte[] data,bool replace)
    {
        var target=Path.Combine(directory,"custody.jsonl");
        var temp=Path.Combine(directory,Guid.NewGuid().ToString("N")+".partial");
        bool created=false;
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;stream.Write(data);stream.Flush(flushToDisk:true);
            }
            File.Move(temp,target,replace);created=false;
        }
        finally {if(created)File.Delete(temp);}
    }
}
