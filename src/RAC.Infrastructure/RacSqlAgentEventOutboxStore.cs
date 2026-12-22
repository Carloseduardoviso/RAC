using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using RAC.Application;
using static RAC.Application.RacAgentEventOutbox;

namespace RAC.Infrastructure;

/// <summary>Caller-owned transaction checkpoint persistence. No connection opening,
/// transaction commit, event delivery, or business effect. A false/exception
/// requires caller rollback if other producer writes have occurred.</summary>
public sealed class RacSqlAgentEventOutboxStore : IRacAgentEventOutboxStore
{
    private const int MaxSnapshotBytes=32*1024*1024;
    private readonly SqlConnection connection;
    private readonly SqlTransaction transaction;

    public RacSqlAgentEventOutboxStore(SqlConnection connection,SqlTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if(connection.State!=ConnectionState.Open||transaction.Connection!=connection||
            transaction.IsolationLevel!=IsolationLevel.Serializable)
            throw new ArgumentException("An open connection and its active serializable caller transaction are required.");
        this.connection=connection;this.transaction=transaction;
    }

    public State Read(StreamKey key)=>ReadLocked(key)??throw new KeyNotFoundException("Outbox stream not persisted.");

    public bool TryCommit(long expectedRevision,State next)
    {
        EnsureTransaction();
        ArgumentNullException.ThrowIfNull(next);
        if(expectedRevision<0||expectedRevision==long.MaxValue||next.Revision!=expectedRevision+1)
            return false;

        var current=ReadLocked(next.Key);
        if((current?.Revision??0)!=expectedRevision)return false;
        // A valid checkpoint alone does not prove that the proposal follows this
        // committed stream. Validate the full state and the one adjacent transition.
        var verified=Restore(next.Key,next.Revision,Capture(next));
        ValidateTransition(current,verified);

        var bytes=JsonSerializer.SerializeToUtf8Bytes(Capture(verified));
        if(bytes.Length>MaxSnapshotBytes)throw new InvalidOperationException("Outbox snapshot exceeds capacity.");
        var digest=SHA256.HashData(bytes);
        using var command=connection.CreateCommand();
        command.Transaction=transaction;
        command.CommandText=current is null?
            """
            INSERT INTO dbo.RacAgentEventOutboxCheckpoint
            (StreamSha256,SchemaVersion,Sender,Recipient,Kind,CorrelationId,Revision,SnapshotSha256,SnapshotBytes)
            VALUES (@stream,@schema,@sender,@recipient,@kind,@correlation,@revision,@digest,@bytes)
            """:
            """
            UPDATE dbo.RacAgentEventOutboxCheckpoint SET Revision=@revision,SnapshotSha256=@digest,SnapshotBytes=@bytes
            WHERE StreamSha256=@stream AND Revision=@expected
            """;
        Add(command,"@stream",SqlDbType.Binary,32,KeyDigest(verified.Key));
        Add(command,"@revision",SqlDbType.BigInt,0,verified.Revision);
        Add(command,"@digest",SqlDbType.Binary,32,digest);
        Add(command,"@bytes",SqlDbType.VarBinary,-1,bytes);
        if(current is null)
        {
            Add(command,"@schema",SqlDbType.Int,0,verified.Key.SchemaVersion);
            Add(command,"@sender",SqlDbType.NVarChar,96,verified.Key.Sender);
            Add(command,"@recipient",SqlDbType.NVarChar,96,verified.Key.Recipient);
            Add(command,"@kind",SqlDbType.Int,0,(int)verified.Key.Kind);
            Add(command,"@correlation",SqlDbType.UniqueIdentifier,0,verified.Key.CorrelationId);
        }
        else Add(command,"@expected",SqlDbType.BigInt,0,expectedRevision);
        var affected=command.ExecuteNonQuery();
        if(affected!=1)throw new InvalidOperationException("Outbox checkpoint write did not affect exactly one row.");
        return true;
    }

    private State? ReadLocked(StreamKey key)
    {
        EnsureTransaction();
        ValidateKey(key);
        using var command=connection.CreateCommand();
        command.Transaction=transaction;
        // Serializable key-range lock serializes first insert as well as updates.
        command.CommandText="""
            SELECT SchemaVersion,Sender,Recipient,Kind,CorrelationId,Revision,SnapshotSha256,
                   DATALENGTH(SnapshotBytes),SnapshotBytes
            FROM dbo.RacAgentEventOutboxCheckpoint WITH (UPDLOCK,HOLDLOCK)
            WHERE StreamSha256=@stream
            """;
        Add(command,"@stream",SqlDbType.Binary,32,KeyDigest(key));
        using var reader=command.ExecuteReader(CommandBehavior.SequentialAccess);
        if(!reader.Read())return null;
        var independentlyReadKey=new StreamKey(reader.GetInt32(0),reader.GetString(1),reader.GetString(2),
            (RacMessageKind)reader.GetInt32(3),reader.GetGuid(4));
        var revision=reader.GetInt64(5);
        var digest=reader.GetFieldValue<byte[]>(6);
        var length=reader.GetInt64(7);
        if(independentlyReadKey!=key||revision<=0||digest.Length!=32||length is <2 or >MaxSnapshotBytes)
            throw new InvalidOperationException("Outbox persisted identity or size is invalid.");
        var bytes=reader.GetFieldValue<byte[]>(8);
        if(bytes.Length!=length||!CryptographicOperations.FixedTimeEquals(digest,SHA256.HashData(bytes)))
            throw new InvalidOperationException("Outbox persisted snapshot digest mismatch.");
        Snapshot snapshot;
        try {snapshot=JsonSerializer.Deserialize<Snapshot>(bytes)??throw new JsonException("Null checkpoint.");}
        catch(JsonException){throw new InvalidOperationException("Outbox persisted snapshot JSON is invalid.");}
        var restored=Restore(independentlyReadKey,revision,snapshot);
        // Reject noncanonical JSON/duplicate or unknown fields, even if its digest
        // has been recomputed. This still is not authentication of the database.
        if(!bytes.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(Capture(restored))))
            throw new InvalidOperationException("Outbox persisted snapshot is not canonical.");
        return restored;
    }

    private static void ValidateTransition(State? current,State next)
    {
        var now=next.ChangedUtc;
        State expected;
        if(current is null)
        {
            if(next.Entries.Count!=1)throw new InvalidOperationException("First commit must enqueue one event.");
            var first=next.Entries[0].Event;
            expected=Enqueue(Create(first),first,now);
        }
        else if(next.Entries.Count==current.Entries.Count+1)
            expected=Enqueue(current,next.Entries[^1].Event,now);
        else
        {
            if(next.Entries.Count!=current.Entries.Count)
                throw new InvalidOperationException("Outbox transition cannot truncate history.");
            var head=current.Entries.Select((entry,index)=>(entry,index))
                .FirstOrDefault(x=>x.entry.Status!=DeliveryStatus.Acknowledged);
            if(head.entry is null)throw new InvalidOperationException("No active head for transition.");
            var before=head.entry;var after=next.Entries[head.index];
            if(before.Status==DeliveryStatus.Pending&&after.Status==DeliveryStatus.Leased)
            {
                // Claim creates a random lease identity. Compare all other fields
                // with the machine's proposed claim and retain the supplied lease.
                expected=Claim(current,now);
                var proposed=expected.Entries.ToArray();
                proposed[head.index]=proposed[head.index] with{LeaseId=after.LeaseId};
                var snapshot=Capture(expected) with{Entries=proposed};
                expected=Restore(expected.Key,expected.Revision,snapshot);
            }
            else if(before.Status==DeliveryStatus.Leased&&after.Status==DeliveryStatus.Acknowledged)
                expected=Acknowledge(current,before.Event.Message.Id,before.LeaseId!.Value,before.Event.PayloadSha256,now);
            else if(before.Status==DeliveryStatus.Leased&&after.Status is DeliveryStatus.Pending or DeliveryStatus.DeadLetter)
                expected=now>=before.LeaseUntilUtc!.Value?RecoverExpired(current,now):
                    Fail(current,before.Event.Message.Id,before.LeaseId!.Value,now);
            else throw new InvalidOperationException("Outbox transition is not allowed.");
        }
        if(expected.Key!=next.Key||expected.Revision!=next.Revision||expected.ChangedUtc!=next.ChangedUtc||
            !expected.Entries.SequenceEqual(next.Entries))
            throw new InvalidOperationException("Outbox proposal is not the exact adjacent transition.");
    }

    private void EnsureTransaction()
    {
        if(connection.State!=ConnectionState.Open||transaction.Connection!=connection||
            transaction.IsolationLevel!=IsolationLevel.Serializable)
            throw new InvalidOperationException("The caller-owned serializable transaction is not active.");
    }

    private static void ValidateKey(StreamKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if(key.SchemaVersion!=RacVersionedAgentEvent.CurrentSchemaVersion)
            throw new ArgumentException("Unsupported outbox stream schema.");
        _=RacVersionedAgentEvent.Create(key.Sender,key.Recipient,key.Kind,"outbox stream identity",
            key.CorrelationId,1,DateTimeOffset.UnixEpoch);
    }

    private static byte[] KeyDigest(StreamKey key)=>SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_AGENT_OUTBOX_STREAM_V1",Key=key}));

    private static void Add(SqlCommand command,string name,SqlDbType type,int size,object value)
    {
        var parameter=size==0?command.Parameters.Add(name,type):command.Parameters.Add(name,type,size);
        parameter.Value=value;
    }
}
