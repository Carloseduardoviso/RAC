using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using RAC.Application;

namespace RAC.Infrastructure;

/// <summary>Local authenticated checkpoint storage. Requires an independently retained floor and
/// a dedicated externally provisioned HMAC key; cannot detect rollback above that floor.</summary>
public static class ResearchAbstentionCheckpointStore
{
    private const int PayloadSize=48;
    private const int StateSize=80;
    private static readonly byte[] Domain=Encoding.ASCII.GetBytes("RAC-RESEARCH-CHECKPOINT-STORE-V1\0");

    public sealed record Outcome(ResearchAbstentionRegistryVersion.Result Verification,
        ResearchAbstentionRegistryVersion.Checkpoint PersistedCheckpoint)
    {
        public bool TradingAuthorized=>false;
    }

    // Explicit bootstrap only. Never resets an existing file.
    public static void Initialize(string directory,byte[] key,ResearchAbstentionRegistryVersion.Checkpoint anchor,DateTimeOffset now)
    {
        ValidateKey(key);
        ValidateCheckpoint(anchor,now);
        using var guard=Lock(directory);
        Write(directory,Encode(anchor,key),false);
    }

    public static ResearchAbstentionRegistryVersion.Checkpoint Read(string directory,byte[] key,
        ResearchAbstentionRegistryVersion.Checkpoint externalFloor,DateTimeOffset now)
    {
        ValidateKey(key);
        using var guard=Lock(directory);
        return ReadLocked(directory,key,externalFloor,now);
    }

    public static Outcome VerifyAndAdvance(string directory,byte[] key,
        ResearchAbstentionRegistryVersion.Checkpoint externalFloor,
        byte[] input,byte[] report,byte[] envelope,byte[] signature,string sourceId,string trustedEnvelopeSha256,DateTimeOffset now)
        => VerifyAndAdvanceCoordinated(directory,key,externalFloor,input,report,envelope,signature,sourceId,
            trustedEnvelopeSha256,now,null,null);

    internal static Outcome VerifyAndAdvanceCoordinated(string directory,byte[] key,
        ResearchAbstentionRegistryVersion.Checkpoint externalFloor,
        byte[] input,byte[] report,byte[] envelope,byte[] signature,string sourceId,string trustedEnvelopeSha256,DateTimeOffset now,
        Action<ResearchAbstentionRegistryVersion.Checkpoint,Outcome>? prepare,Action<Outcome>? complete)
    {
        ValidateKey(key);
        using var guard=Lock(directory);
        var current=ReadLocked(directory,key,externalFloor,now);
        var verification=ResearchAbstentionRegistryVersion.Verify(input,report,envelope,signature,sourceId,
            trustedEnvelopeSha256,current,now);
        var next=verification.NextCheckpoint;
        if(next is not null && next.Version>current.Version) ValidateCheckpoint(next,now);
        else next=current;
        var outcome=new Outcome(verification,next);
        prepare?.Invoke(current,outcome);
        if(next.Version>current.Version) Write(directory,Encode(next,key),true);
        complete?.Invoke(outcome);
        return outcome;
    }

    internal static T WithLockedRead<T>(string directory,byte[] key,
        ResearchAbstentionRegistryVersion.Checkpoint floor,DateTimeOffset now,
        Func<ResearchAbstentionRegistryVersion.Checkpoint,T> action)
    {
        ValidateKey(key);
        using var guard=Lock(directory);
        return action(ReadLocked(directory,key,floor,now));
    }

    private static FileStream Lock(string directory)
    {
        if(!Directory.Exists(directory))throw new DirectoryNotFoundException();
        // The caller must designate a dedicated local directory; cooperative writers share this lock.
        return new FileStream(Path.Combine(directory,"checkpoint.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }

    private static ResearchAbstentionRegistryVersion.Checkpoint ReadLocked(string directory,byte[] key,
        ResearchAbstentionRegistryVersion.Checkpoint floor,DateTimeOffset now)
    {
        ValidateCheckpoint(floor,now);
        using var stream=new FileStream(Path.Combine(directory,"checkpoint.bin"),FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length!=StateSize)throw new InvalidDataException("Invalid checkpoint length.");
        byte[] data=new byte[StateSize];
        stream.ReadExactly(data);
        if(stream.ReadByte()!=-1)throw new InvalidDataException("Checkpoint changed while reading.");
        var body=data.AsSpan(0,PayloadSize);
        if(!CryptographicOperations.FixedTimeEquals(Tag(body,key),data.AsSpan(PayloadSize)))
            throw new InvalidDataException("Checkpoint authentication failed.");
        var actual=new ResearchAbstentionRegistryVersion.Checkpoint(BinaryPrimitives.ReadInt64BigEndian(body),
            Convert.ToHexString(body.Slice(8,32)),new DateTimeOffset(BinaryPrimitives.ReadInt64BigEndian(body.Slice(40)),TimeSpan.Zero));
        ValidateCheckpoint(actual,now);
        if(actual.Version<floor.Version || (actual.Version==floor.Version &&
            (!string.Equals(actual.EnvelopeSha256,floor.EnvelopeSha256,StringComparison.OrdinalIgnoreCase) ||
             actual.IssuedUtc!=floor.IssuedUtc)) || (actual.Version>floor.Version && actual.IssuedUtc<=floor.IssuedUtc))
            throw new InvalidDataException("Stored checkpoint rolled back or conflicts with external floor.");
        return actual;
    }

    private static byte[] Encode(ResearchAbstentionRegistryVersion.Checkpoint checkpoint,byte[] key)
    {
        var body=new byte[PayloadSize];
        BinaryPrimitives.WriteInt64BigEndian(body,checkpoint.Version);
        Convert.FromHexString(checkpoint.EnvelopeSha256).CopyTo(body,8);
        BinaryPrimitives.WriteInt64BigEndian(body.AsSpan(40),checkpoint.IssuedUtc.UtcTicks);
        return [..body,..Tag(body,key)];
    }

    private static byte[] Tag(ReadOnlySpan<byte> body,byte[] key)
        {
        byte[] payload=[..Domain,..body];
        return HMACSHA256.HashData(key,payload);
    }

    private static void ValidateKey(byte[] key)
    {
        if(key is null || key.Length!=32 || key.All(b=>b==0))
            throw new ArgumentException("A dedicated 32-byte authentication key is required.");
    }

    private static void ValidateCheckpoint(ResearchAbstentionRegistryVersion.Checkpoint checkpoint,DateTimeOffset now)
    {
        if(checkpoint is null || checkpoint.Version<1 || checkpoint.IssuedUtc.Offset!=TimeSpan.Zero ||
            checkpoint.IssuedUtc>now || checkpoint.EnvelopeSha256 is not {Length:64} ||
            !checkpoint.EnvelopeSha256.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid trusted checkpoint.");
    }

    private static void Write(string directory,byte[] data,bool replace)
    {
        var target=Path.Combine(directory,"checkpoint.bin");
        var temporary=Path.Combine(directory,Guid.NewGuid().ToString("N")+".partial");
        bool created=false;
        try
        {
            using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;
                stream.Write(data);
                stream.Flush(flushToDisk:true);
            }
            File.Move(temporary,target,overwrite:replace);
            created=false;
        }
        finally { if(created)File.Delete(temporary); }
    }
}
