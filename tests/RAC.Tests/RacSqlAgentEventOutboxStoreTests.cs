using Microsoft.Data.SqlClient;
using System.Data;
using RAC.Application;
using RAC.Infrastructure;
using static RAC.Application.RacAgentEventOutbox;
namespace RAC.Tests;
public sealed class RacSqlAgentEventOutboxStoreTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly Guid Correlation=Guid.Parse("be243347-320e-493b-84f6-9bd0c3c962c6");
    private static RacVersionedAgentEvent.Envelope Event(long sequence=1,string content="synthetic report",Guid? correlation=null)=>
        RacVersionedAgentEvent.Create("rebeca","ana",RacMessageKind.Report,content,correlation??Correlation,sequence,Now);
    private static State Initial()=>Enqueue(Create(Event()),Event(),Now);
    private sealed class Fixture:IDisposable
    {
        private readonly string name="RAC_OUTBOX_TEST_"+Guid.NewGuid().ToString("N");
        private bool created;
        private SqlConnection Connection(string db)=>new(new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=db,IntegratedSecurity=true,
            TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
        }.ConnectionString);
        public SqlConnection Open()
        {
            var connection=Connection(name);connection.Open();return connection;
        }
        public Fixture()
        {
            try
            {
                using(var master=Connection("master"))
                {
                    master.Open();
                    using var guard=new SqlCommand("SELECT CONVERT(int,SERVERPROPERTY('IsLocalDB'))",master);
                    if(Convert.ToInt32(guard.ExecuteScalar())!=1)throw new InvalidOperationException("LocalDB required.");
                    using var create=new SqlCommand($"CREATE DATABASE [{name}]",master);
                    create.ExecuteNonQuery();created=true;
                }
                using var connection=Open();
                using var schema=new SqlCommand(File.ReadAllText(SchemaPath()),connection);
                schema.ExecuteNonQuery();
                using var producer=new SqlCommand("CREATE TABLE dbo.OutboxProducerFixture (Id int NOT NULL PRIMARY KEY)",connection);
                producer.ExecuteNonQuery();
            }
            catch {Dispose();throw;}
        }
        private static string SchemaPath()
        {
            for(DirectoryInfo? dir=new(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
            {
                var path=Path.Combine(dir.FullName,"docs","ETAPA-20-02-OUTBOX-LOCALDB.sql");
                if(File.Exists(path))return path;
            }
            throw new FileNotFoundException("Isolated outbox fixture DDL absent.");
        }
        public void Dispose()
        {
            if(!created)return;
            using var master=Connection("master");master.Open();
            using var drop=new SqlCommand($"DROP DATABASE [{name}]",master);
            drop.ExecuteNonQuery();created=false;
        }
        public bool Commit(long expected,State next)
        {
            using var connection=Open();
            using var tx=connection.BeginTransaction(IsolationLevel.Serializable);
            IRacAgentEventOutboxStore store=new RacSqlAgentEventOutboxStore(connection,tx);
            var result=store.TryCommit(expected,next);
            if(result)tx.Commit();else tx.Rollback();
            return result;
        }
        public State Read(StreamKey key)
        {
            using var connection=Open();
            using var tx=connection.BeginTransaction(IsolationLevel.Serializable);
            IRacAgentEventOutboxStore store=new RacSqlAgentEventOutboxStore(connection,tx);
            var state=store.Read(key);
            tx.Commit();return state;
        }
    }
    [Fact]
    public void Persistent_checkpoint_reopens_lease_and_ack_advisory_only()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var initial=Initial();
        Assert.True(db.Commit(0,initial));
        var first=db.Read(initial.Key);
        Assert.Equal(initial.Entries[0],first.Entries[0]);
        var claimed=Claim(first,Now.AddSeconds(1));
        Assert.True(db.Commit(first.Revision,claimed));
        var reopened=db.Read(initial.Key);
        Assert.Equal(claimed.Entries[0],reopened.Entries[0]);
        Assert.False(reopened.ExecutionAuthorized);Assert.False(reopened.TradingAuthorized);
        var ack=Acknowledge(reopened,Event().Message.Id,reopened.Entries[0].LeaseId!.Value,Event().PayloadSha256,Now.AddSeconds(2));
        Assert.True(db.Commit(reopened.Revision,ack));
        Assert.Equal(DeliveryStatus.Acknowledged,db.Read(initial.Key).Entries[0].Status);
    }
    [Fact]
    public void Producer_and_outbox_commit_or_rollback_together_in_caller_transaction()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var initial=Initial();
        void ProducerWrite(bool commit)
        {
            using var connection=db.Open();
            using var tx=connection.BeginTransaction(IsolationLevel.Serializable);
            using var insert=new SqlCommand("INSERT INTO dbo.OutboxProducerFixture (Id) VALUES (1)",connection,tx);
            Assert.Equal(1,insert.ExecuteNonQuery());
            IRacAgentEventOutboxStore store=new RacSqlAgentEventOutboxStore(connection,tx);
            Assert.True(store.TryCommit(0,initial));
            if(commit)tx.Commit();else tx.Rollback();
        }
        int ProducerCount()
        {
            using var connection=db.Open();
            using var count=new SqlCommand("SELECT COUNT(*) FROM dbo.OutboxProducerFixture",connection);
            return (int)count.ExecuteScalar()!;
        }
        ProducerWrite(false);
        Assert.Equal(0,ProducerCount());
        Assert.Throws<KeyNotFoundException>(()=>db.Read(initial.Key));
        ProducerWrite(true);
        Assert.Equal(1,ProducerCount());
        Assert.Equal(1,db.Read(initial.Key).Revision);
    }
    [Fact]
    public async Task Competing_first_insert_and_lease_each_have_one_winner()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var initial=Initial();
        var insert=await Task.WhenAll(Task.Run(()=>db.Commit(0,initial)),Task.Run(()=>db.Commit(0,initial)));
        Assert.Single(insert,x=>x);
        var current=db.Read(initial.Key);
        var a=Claim(current,Now.AddSeconds(1));var b=Claim(current,Now.AddSeconds(1));
        Assert.NotEqual(a.Entries[0].LeaseId,b.Entries[0].LeaseId);
        var claims=await Task.WhenAll(Task.Run(()=>db.Commit(current.Revision,a)),Task.Run(()=>db.Commit(current.Revision,b)));
        Assert.Single(claims,x=>x);
        var stored=db.Read(initial.Key);
        Assert.Equal(claims[0]?a.Entries[0].LeaseId:b.Entries[0].LeaseId,stored.Entries[0].LeaseId);
        Assert.Equal(2,stored.Revision);
    }
    [Fact]
    public void Stale_revision_and_structurally_valid_fork_cannot_overwrite_committed_event()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var initial=Initial();
        Assert.True(db.Commit(0,initial));
        Assert.False(db.Commit(0,initial));
        var forkEvent=Event(content:"different synthetic report");
        var fork=Claim(Enqueue(Create(forkEvent),forkEvent,Now),Now.AddSeconds(1));
        Assert.Throws<InvalidOperationException>(()=>db.Commit(initial.Revision,fork));
        Assert.Equal(initial.Entries[0],db.Read(initial.Key).Entries[0]);
        var claim=Claim(initial,Now.AddSeconds(1));Assert.True(db.Commit(1,claim));
        Assert.False(db.Commit(1,Claim(initial,Now.AddSeconds(1))));
    }
    [Fact]
    public void Stored_snapshot_digest_is_checked_before_restore_and_corruption_blocks_reads()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var initial=Initial();Assert.True(db.Commit(0,initial));
        using(var connection=db.Open())
        {
            using var tamper=new SqlCommand("UPDATE dbo.RacAgentEventOutboxCheckpoint SET SnapshotBytes=0x7B7D",connection);
            Assert.Equal(1,tamper.ExecuteNonQuery());
        }
        Assert.Throws<InvalidOperationException>(()=>db.Read(initial.Key));
        Assert.Throws<InvalidOperationException>(()=>db.Commit(1,Claim(initial,Now.AddSeconds(1))));
    }
    [Fact]
    public void Keys_are_isolated_and_absence_is_not_empty_persisted_state()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var initial=Initial();
        var anotherEvent=Event(correlation:Guid.NewGuid());var another=Enqueue(Create(anotherEvent),anotherEvent,Now);
        Assert.Throws<KeyNotFoundException>(()=>db.Read(initial.Key));
        Assert.True(db.Commit(0,initial));
        Assert.Throws<KeyNotFoundException>(()=>db.Read(another.Key));
        Assert.True(db.Commit(0,another));
        Assert.Equal(initial.Entries[0],db.Read(initial.Key).Entries[0]);
        Assert.Equal(another.Entries[0],db.Read(another.Key).Entries[0]);
    }
    [Fact]
    public void Store_requires_open_connection_and_caller_serializable_transaction()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();using var connection=db.Open();using var second=db.Open();
        using(var weak=connection.BeginTransaction(IsolationLevel.ReadCommitted))
        {
            Assert.Throws<ArgumentException>(()=>new RacSqlAgentEventOutboxStore(connection,weak));
            weak.Rollback();
        }
        using var tx=connection.BeginTransaction(IsolationLevel.Serializable);
        Assert.Throws<ArgumentException>(()=>new RacSqlAgentEventOutboxStore(second,tx));
        var store=new RacSqlAgentEventOutboxStore(connection,tx);
        tx.Rollback();
        Assert.Throws<InvalidOperationException>(()=>{ _=store.Read(Initial().Key); });
    }
    [Fact]
    public void Persisted_expired_lease_can_be_recovered_without_claiming_subsequent_sequence()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var initial=Initial();
        Assert.True(db.Commit(0,initial));
        var two=Enqueue(initial,Event(2),Now);Assert.True(db.Commit(1,two));
        var claim=Claim(two,Now);Assert.True(db.Commit(2,claim));
        var restored=db.Read(initial.Key);
        var expired=restored.Entries[0].LeaseUntilUtc!.Value;
        var recovered=RecoverExpired(restored,expired);Assert.True(db.Commit(restored.Revision,recovered));
        var retry=Claim(db.Read(initial.Key),expired.AddMinutes(1));Assert.True(db.Commit(recovered.Revision,retry));
        var current=db.Read(initial.Key);
        Assert.Equal(2,current.Entries[0].Attempts);
        Assert.NotEqual(claim.Entries[0].LeaseId,current.Entries[0].LeaseId);
        Assert.Equal(DeliveryStatus.Pending,current.Entries[1].Status);
    }
}