using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;

namespace RAC.Infrastructure;

/// <summary>Bounded local custody journal. Authenticity depends on an independent HMAC key
/// and a retained external head. Checkpoint and journal use a recoverable authenticated intent.</summary>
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
    private sealed record Intent(Entry Entry,ResearchAbstentionRegistryVersion.Checkpoint Before,ResearchAbstentionRegistryVersion.Checkpoint After);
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
        RequireNoPending(directory);
        return ReadLocked(directory,journalKey,externalHead).Head;
    }

    public sealed record ConsistentState(Head Head,ResearchAbstentionRegistryVersion.Checkpoint Checkpoint)
    {
        public bool TradingAuthorized=>false;
    }

    // Read-only evidence inspection under the same lock order as the coordinated writer.
    public static ConsistentState ReadConsistentState(string journalDirectory,byte[] journalKey,Head externalHead,
        string checkpointDirectory,byte[] checkpointKey,ResearchAbstentionRegistryVersion.Checkpoint checkpointFloor,DateTimeOffset now)
    {
        ValidateKey(journalKey);
        if(checkpointKey is null || CryptographicOperations.FixedTimeEquals(journalKey,checkpointKey))
            throw new ArgumentException("Dedicated independent journal key required.");
        using var guard=Lock(journalDirectory);
        RequireNoPending(journalDirectory);
        var state=ReadLocked(journalDirectory,journalKey,externalHead);
        return ResearchAbstentionCheckpointStore.WithLockedRead(checkpointDirectory,checkpointKey,checkpointFloor,now,current=>
        {
            long expectedVersion=state.LastEntry?.CheckpointVersion ?? checkpointFloor.Version;
            string expectedHash=state.LastEntry?.CheckpointSha256 ?? checkpointFloor.EnvelopeSha256;
            if(current.Version!=expectedVersion || !string.Equals(current.EnvelopeSha256,expectedHash,StringComparison.OrdinalIgnoreCase) ||
                (state.LastUtc is DateTimeOffset last && last>now))
                throw new InvalidDataException("Journal and checkpoint do not match.");
            return new ConsistentState(state.Head,current);
        });
    }

    public static Receipt VerifyAndRecord(string journalDirectory,byte[] journalKey,Head externalHead,
        string checkpointDirectory,byte[] checkpointKey,ResearchAbstentionRegistryVersion.Checkpoint checkpointFloor,
        byte[] input,byte[] report,byte[] envelope,byte[] signature,string sourceId,string trustedEnvelopeSha256,DateTimeOffset now)
        => VerifyAndRecordCore(journalDirectory,journalKey,externalHead,checkpointDirectory,checkpointKey,checkpointFloor,
            input,report,envelope,signature,sourceId,trustedEnvelopeSha256,now,null);

    internal static Receipt VerifyAndRecordCore(string journalDirectory,byte[] journalKey,Head externalHead,
        string checkpointDirectory,byte[] checkpointKey,ResearchAbstentionRegistryVersion.Checkpoint checkpointFloor,
        byte[] input,byte[] report,byte[] envelope,byte[] signature,string sourceId,string trustedEnvelopeSha256,DateTimeOffset now,
        Action<string>? fault)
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
        RequireNoPending(journalDirectory);
        var state=ReadLocked(journalDirectory,journalKey,externalHead);
        if(state.Head.Count>=MaximumEntries || state.Bytes.Length>MaximumJournalBytes-4096 ||
            (state.LastUtc is DateTimeOffset previous && now<previous))
            throw new InvalidDataException("Journal capacity or clock violation.");
        Receipt? receipt=null;
        Intent? intent=null;
        ResearchAbstentionCheckpointStore.VerifyAndAdvanceCoordinated(checkpointDirectory,checkpointKey,checkpointFloor,
            input,report,envelope,signature,sourceId,trustedEnvelopeSha256,now,
            (before,outcome)=>
            {
                var v=outcome.Verification;
                var entry=new Entry(state.Head.Count+1,state.Head.Sha256,now.ToUniversalTime(),sourceId,
                    Hash(input),Hash(report),Hash(envelope),Hash(signature),outcome.PersistedCheckpoint.Version,
                    outcome.PersistedCheckpoint.EnvelopeSha256,v.VersionVerified,v.RegistryVerified,v.SignatureVerified,v.ReplayConsistent,v.Reason);
                intent=new(entry,before,outcome.PersistedCheckpoint);
                WritePending(journalDirectory,intent,journalKey);
                fault?.Invoke("AFTER_INTENT");
            },
            _=>
            {
                fault?.Invoke("AFTER_CHECKPOINT");
                receipt=Append(journalDirectory,state.Bytes,intent!.Entry,journalKey);
                fault?.Invoke("AFTER_JOURNAL");
                File.Delete(PendingPath(journalDirectory));
            });
        return receipt!;
    }

    // Recovery is explicit. No new verification or trading authorization is performed.
    public static Receipt? RecoverPending(string journalDirectory,byte[] journalKey,Head externalHead,
        string checkpointDirectory,byte[] checkpointKey,ResearchAbstentionRegistryVersion.Checkpoint checkpointFloor,DateTimeOffset now)
    {
        ValidateKey(journalKey);
        if(checkpointKey is null || CryptographicOperations.FixedTimeEquals(journalKey,checkpointKey))
            throw new ArgumentException("Dedicated independent journal key required.");
        using var guard=Lock(journalDirectory);
        var state=ReadLocked(journalDirectory,journalKey,externalHead);
        if(!File.Exists(PendingPath(journalDirectory)))
        {
            // A lost intent is not evidence that recovery is complete. Reconcile both durable files
            // even when no pending marker exists, under the normal journal/checkpoint lock order.
            return ResearchAbstentionCheckpointStore.WithLockedRead<Receipt?>(checkpointDirectory,checkpointKey,checkpointFloor,now,current=>
            {
                var expectedVersion=state.LastEntry?.CheckpointVersion ?? checkpointFloor.Version;
                var expectedHash=state.LastEntry?.CheckpointSha256 ?? checkpointFloor.EnvelopeSha256;
                if(current.Version!=expectedVersion || !string.Equals(current.EnvelopeSha256,expectedHash,StringComparison.OrdinalIgnoreCase) ||
                    (state.LastUtc is DateTimeOffset last && last>now))
                    throw new InvalidDataException("Journal and checkpoint do not match; manual recovery required.");
                return null;
            });
        }
        var intent=ReadPending(journalDirectory,journalKey);
        return ResearchAbstentionCheckpointStore.WithLockedRead(checkpointDirectory,checkpointKey,checkpointFloor,now,current=>
        {
            if(intent.Entry.RecordedUtc>now)throw new InvalidDataException("Intent is from future.");
            Entry entry;
            if(current==intent.After) entry=intent.Entry;
            else if(current==intent.Before)
                entry=intent.Entry with {CheckpointVersion=current.Version,CheckpointSha256=current.EnvelopeSha256,
                    VersionVerified=false,RegistryVerified=false,SignatureVerified=false,ReplayConsistent=false,Reason="CUSTODY_ABORTED_BEFORE_CHECKPOINT"};
            else throw new InvalidDataException("Checkpoint conflicts with pending intent.");
            var expectedHead=new Head(entry.Sequence,Hash(EncodeFrame(entry,journalKey)));
            Receipt receipt;
            if(state.Head==expectedHead)receipt=new(expectedHead,entry);
            else
            {
                if(state.Head.Count!=entry.Sequence-1 || state.Head.Sha256!=entry.PreviousSha256 ||
                    (state.LastUtc is DateTimeOffset previous && entry.RecordedUtc<previous))
                    throw new InvalidDataException("Journal conflicts with pending intent.");
                receipt=Append(journalDirectory,state.Bytes,entry,journalKey);
            }
            File.Delete(PendingPath(journalDirectory));
            return receipt;
        });
    }

    private static string PendingPath(string directory)=>Path.Combine(directory,"custody.pending");
    private static void RequireNoPending(string directory)
    {
        if(File.Exists(PendingPath(directory)))throw new InvalidDataException("Custody recovery required.");
    }
    private static byte[] EncodeFrame(Entry entry,byte[] key)
    {
        var payload=JsonSerializer.SerializeToUtf8Bytes(entry);
        return JsonSerializer.SerializeToUtf8Bytes(new Frame(Convert.ToBase64String(payload),Convert.ToHexString(Tag(payload,key))));
    }
    private static Receipt Append(string directory,byte[] prior,Entry entry,byte[] key)
    {
        var frame=EncodeFrame(entry,key);
        byte[] next=[..prior,..frame,10];
        if(next.Length>MaximumJournalBytes || frame.Length>4096 || entry.Sequence>MaximumEntries)
            throw new InvalidDataException("Journal capacity exceeded.");
        Write(directory,next,true);
        return new(new Head(entry.Sequence,Hash(frame)),entry);
    }
    private static byte[] IntentTag(byte[] payload,byte[] key)
    {
        byte[] data=[..Encoding.ASCII.GetBytes("RAC-RESEARCH-CUSTODY-INTENT-V1\0"),..payload];
        return HMACSHA256.HashData(key,data);
    }
    private static void WritePending(string directory,Intent intent,byte[] key)
    {
        var payload=JsonSerializer.SerializeToUtf8Bytes(intent);
        var frame=JsonSerializer.SerializeToUtf8Bytes(new Frame(Convert.ToBase64String(payload),Convert.ToHexString(IntentTag(payload,key))));
        Write(directory,frame,false,"custody.pending");
    }
    private static Intent ReadPending(string directory,byte[] key)
    {
        using var stream=new FileStream(PendingPath(directory),FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <1 or >8192)throw new InvalidDataException("Invalid pending intent size.");
        var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1)throw new InvalidDataException("Intent changed while reading.");
        var frame=JsonSerializer.Deserialize<Frame>(bytes)??throw new InvalidDataException("Invalid intent.");
        if(!bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(frame)) || !ValidHash(frame.MacHex))
            throw new InvalidDataException("Invalid intent frame.");
        var payload=Convert.FromBase64String(frame.PayloadBase64);
        if(!CryptographicOperations.FixedTimeEquals(IntentTag(payload,key),Convert.FromHexString(frame.MacHex)))
            throw new InvalidDataException("Intent authentication failed.");
        var intent=JsonSerializer.Deserialize<Intent>(payload)??throw new InvalidDataException("Invalid intent payload.");
        if(!payload.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(intent)) ||
            intent.Entry.CheckpointVersion!=intent.After.Version || intent.Entry.CheckpointSha256!=intent.After.EnvelopeSha256)
            throw new InvalidDataException("Intent consistency failed.");
        return intent;
    }

    private static (Head Head,byte[] Bytes,DateTimeOffset? LastUtc,Entry? LastEntry) ReadLocked(string directory,byte[] key,Head floor)
    {
        if(floor is null || floor.Count<0 || floor.Count>MaximumEntries || !ValidHash(floor.Sha256) ||
            (floor.Count==0 && floor.Sha256!=Genesis.Sha256))throw new InvalidDataException("Invalid external head.");
        using var stream=new FileStream(Path.Combine(directory,"custody.jsonl"),FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>MaximumJournalBytes)throw new InvalidDataException("Journal too large.");
        byte[] bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1 || (bytes.Length>0 && bytes[^1]!=10))throw new InvalidDataException("Incomplete journal.");
        var head=Genesis;DateTimeOffset? last=null;Entry? lastEntry=null;bool floorSeen=floor.Count==0;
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
            head=new(entry.Sequence,Hash(line));last=entry.RecordedUtc;lastEntry=entry;
            if(head.Count==floor.Count)floorSeen=string.Equals(head.Sha256,floor.Sha256,StringComparison.OrdinalIgnoreCase);
        }
        if(!floorSeen)throw new InvalidDataException("Journal rollback or external head mismatch.");
        return(head,bytes,last,lastEntry);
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
    private static void Write(string directory,byte[] data,bool replace,string name="custody.jsonl")
    {
        var target=Path.Combine(directory,name);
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
