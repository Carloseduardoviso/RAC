using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using static RAC.Application.RacAgentEventOutbox;

namespace RAC.Tests;

public sealed class RacAtomicAgentEventProducerTests
{
    private static readonly DateTimeOffset Now=new(2026,12,22,12,0,0,TimeSpan.Zero);
    private static readonly Guid Correlation=Guid.Parse("14baa4a5-142a-4be6-9547-0dce9d162eaa");
    private static RacVersionedAgentEvent.Envelope Event(long sequence=1,string content="synthetic report",DateTimeOffset? time=null)=>
        RacVersionedAgentEvent.Create("rebeca","ana",RacMessageKind.Report,content,Correlation,sequence,time??Now);

    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class Fixture:IDisposable
    {
        private readonly string connection=new SqlConnectionStringBuilder
        {
            DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog="RAC_OUTBOX_PRODUCER_"+Guid.NewGuid().ToString("N"),
            IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=15
        }.ConnectionString;
        public Factory ContextFactory{get;}
        public Fixture()
        {
            ContextFactory=new(new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection).Options);
            try{using var db=ContextFactory.CreateDbContext();db.Database.Migrate();}
            catch{Dispose();throw;}
        }
        public RacAtomicAgentEventProducer Producer()=>new(ContextFactory);
        public RacAgentMessageRecord[] Messages()
        {
            using var db=ContextFactory.CreateDbContext();
            return db.AgentMessages.AsNoTracking().ToArray();
        }
        public State Read(StreamKey key)
        {
            using var sql=new SqlConnection(connection);sql.Open();
            using var tx=sql.BeginTransaction(IsolationLevel.Serializable);
            var state=new RacSqlAgentEventOutboxStore(sql,tx).Read(key);
            tx.Commit();return state;
        }
        public void Write(long revision,State state)
        {
            using var sql=new SqlConnection(connection);sql.Open();
            using var tx=sql.BeginTransaction(IsolationLevel.Serializable);
            Assert.True(new RacSqlAgentEventOutboxStore(sql,tx).TryCommit(revision,state));
            tx.Commit();
        }
        public void Sql(string fixtureSql)
        {
            using var db=ContextFactory.CreateDbContext();
            db.Database.ExecuteSqlRaw(fixtureSql);
        }
        public void Dispose()
        {
            using var db=ContextFactory.CreateDbContext();db.Database.EnsureDeleted();
        }
    }

    [Fact]
    public async Task Atomic_publish_records_existing_message_and_checkpoint_then_exact_replay_is_noop()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var producer=db.Producer();var evt=Event();
        var first=await producer.PublishAsync("rebeca",evt,Now,default);
        Assert.True(first.Created);
        Assert.Equal(evt.Message.Id,first.MessageId);
        Assert.Equal(1,first.OutboxRevision);
        Assert.False(first.ExecutionAuthorized);Assert.False(first.TradingAuthorized);Assert.False(first.DeliveryAuthorized);
        var row=Assert.Single(db.Messages());
        Assert.Equal(evt.Message.Id,row.Id);Assert.Equal(evt.Message.Content,row.Content);
        Assert.Equal(evt.Message.CreatedUtc,row.CreatedUtc);Assert.Equal(evt.Message.CorrelationId,row.CorrelationId);
        var state=db.Read(Create(evt).Key);Assert.Equal(evt,state.Entries.Single().Event);
        var replay=await db.Producer().PublishAsync("rebeca",evt,Now.AddSeconds(1),default);
        Assert.False(replay.Created);Assert.Equal(1,replay.OutboxRevision);
        Assert.Single(db.Messages());Assert.Equal(state.Entries[0],db.Read(state.Key).Entries[0]);
    }

    [Fact]
    public async Task Stream_continuity_is_enforced_and_duplicate_conflict_does_not_mutate_message()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var producer=db.Producer();var evt=Event();
        Assert.True((await producer.PublishAsync("rebeca",evt,Now,default)).Created);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>producer.PublishAsync("rebeca",Event(3),Now,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>producer.PublishAsync("rebeca",Event(content:"changed"),Now,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>producer.PublishAsync("rebeca",Event(time:Now.AddSeconds(1)),Now.AddSeconds(1),default));
        Assert.Single(db.Messages());
        Assert.True((await producer.PublishAsync("rebeca",Event(2),Now.AddSeconds(1),default)).Created);
        Assert.Equal(2,db.Messages().Length);
        var state=db.Read(Create(evt).Key);Assert.Equal(2,state.Entries.Count);
    }

    [Fact]
    public async Task Concurrent_identical_producers_create_exactly_one_message_and_one_checkpoint()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var evt=Event();
        var results=await Task.WhenAll(Task.Run(()=>db.Producer().PublishAsync("rebeca",evt,Now,default)),
            Task.Run(()=>db.Producer().PublishAsync("rebeca",evt,Now,default)));
        Assert.Single(results,x=>x.Created);
        Assert.Single(db.Messages());
        Assert.Equal(1,db.Read(Create(evt).Key).Revision);
    }

    [Fact]
    public async Task Failure_of_outbox_write_rolls_back_already_inserted_message()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var evt=Event();
        db.Sql("CREATE TRIGGER dbo.TR_OutboxProducerFixtureFailure ON dbo.RacAgentEventOutboxCheckpoint AFTER INSERT AS THROW 51060, 'Synthetic checkpoint failure', 1;");
        await Assert.ThrowsAsync<SqlException>(()=>db.Producer().PublishAsync("rebeca",evt,Now,default));
        Assert.Empty(db.Messages());
        Assert.Throws<KeyNotFoundException>(()=>db.Read(Create(evt).Key));
        db.Sql("DROP TRIGGER dbo.TR_OutboxProducerFixtureFailure");
        Assert.True((await db.Producer().PublishAsync("rebeca",evt,Now,default)).Created);
    }
    [Fact]
    public async Task Message_without_checkpoint_is_rejected_without_silent_adoption()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var evt=Event();
        Assert.True(await new RacAgentMessageStore(db.ContextFactory).SaveAsync(evt.Message,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>db.Producer().PublishAsync("rebeca",evt,Now,default));
        Assert.Single(db.Messages());Assert.Throws<KeyNotFoundException>(()=>db.Read(Create(evt).Key));
    }

    [Fact]
    public async Task Checkpoint_without_message_is_not_repaired_by_replay()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var evt=Event();
        var state=Enqueue(Create(evt),evt,Now);db.Write(0,state);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>db.Producer().PublishAsync("rebeca",evt,Now,default));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>db.Producer().PublishAsync("rebeca",Event(2),Now,default));
        Assert.Empty(db.Messages());Assert.Equal(state.Entries[0],db.Read(state.Key).Entries[0]);
    }

    [Fact]
    public async Task Exact_replay_preserves_existing_lease_and_rejects_regressing_clock()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var evt=Event();
        Assert.True((await db.Producer().PublishAsync("rebeca",evt,Now,default)).Created);
        var first=db.Read(Create(evt).Key);var claimed=Claim(first,Now.AddSeconds(2));db.Write(first.Revision,claimed);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>db.Producer().PublishAsync("rebeca",evt,Now,default));
        var replay=await db.Producer().PublishAsync("rebeca",evt,Now.AddSeconds(3),default);
        Assert.False(replay.Created);Assert.Equal(claimed.Revision,replay.OutboxRevision);
        Assert.Equal(claimed.Entries[0],db.Read(first.Key).Entries[0]);Assert.Single(db.Messages());
    }

    [Fact]
    public async Task Mismatched_producer_nonreport_tamper_and_cancel_cannot_persist()
    {
        if(!OperatingSystem.IsWindows())return;
        using var db=new Fixture();var producer=db.Producer();var evt=Event();
        await Assert.ThrowsAsync<ArgumentException>(()=>producer.PublishAsync("carlos",evt,Now,default));
        var task=RacVersionedAgentEvent.Create("ana","rebeca",RacMessageKind.TaskRequest,"synthetic",Correlation,1,Now);
        await Assert.ThrowsAsync<ArgumentException>(()=>producer.PublishAsync("ana",task,Now,default));
        var risk=RacVersionedAgentEvent.Create("carlos","ana",RacMessageKind.RiskNotice,"synthetic",Correlation,1,Now);
        await Assert.ThrowsAsync<ArgumentException>(()=>producer.PublishAsync("carlos",risk,Now,default));
        await Assert.ThrowsAsync<ArgumentException>(()=>producer.PublishAsync("rebeca",evt with{PayloadSha256="invalid"},Now,default));
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>producer.PublishAsync("rebeca",evt,Now,cancellation.Token));
        Assert.Empty(db.Messages());Assert.Throws<KeyNotFoundException>(()=>db.Read(Create(evt).Key));
    }
}