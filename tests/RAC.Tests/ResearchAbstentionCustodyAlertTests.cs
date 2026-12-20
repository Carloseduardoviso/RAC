using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Application;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyAlertTests:IDisposable
{
    private readonly string dir=Path.Combine(Path.GetTempPath(),"rac-custody-alert-"+Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now=new(2026,12,20,0,0,0,TimeSpan.Zero);
    private static readonly Guid StreamId=new("19d9bb2a-b189-43e1-ab0a-aee280198ee6");
    public ResearchAbstentionCustodyAlertTests()=>Directory.CreateDirectory(dir);
    public void Dispose()=>Directory.Delete(dir,true);

    [Fact]
    public void Typed_notice_uses_only_system_route_and_deterministic_identity()
    {
        var notice=new RacResearchCustodyNotice(StreamId,1,Now,"UNAVAILABLE");
        var ana=notice.BuildMessage("ana");
        var carlos=notice.BuildMessage("carlos");
        Assert.Equal(ana,notice.BuildMessage("ana"));
        Assert.NotEqual(ana.Id,carlos.Id);
        Assert.Equal(ana.CorrelationId,carlos.CorrelationId);
        Assert.Equal("research-custody-monitor",ana.Sender);
        Assert.Equal(RacMessageKind.CustodyNotice,ana.Kind);
        Assert.Equal("CustodyNotice",RacAgentMessageStore.Validate(ana).Kind);
        using var doc=JsonDocument.Parse(ana.Content);
        Assert.False(doc.RootElement.GetProperty("TradingAuthorized").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("HumanReviewRequired").GetBoolean());
        Assert.Throws<ArgumentException>(()=>notice.BuildMessage("gabriel"));
        Assert.Throws<ArgumentException>(()=>RacAgentMessageStore.Validate(ana with{Sender="carlos"}));
        Assert.Throws<ArgumentException>(()=>RacAgentMessageStore.Validate(ana with{Id=Guid.NewGuid()}));
        Assert.Throws<ArgumentException>(()=>RacAgentMessageStore.Validate(ana with{CorrelationId=Guid.NewGuid()}));
        Assert.Throws<ArgumentException>(()=>RacAgentMessageStore.Validate(ana with{Content=ana.Content.Replace("\"TradingAuthorized\":false","\"TradingAuthorized\":true")}));
        Assert.Throws<ArgumentException>(()=>RacAgentMessageStore.Validate(ana with{Kind=RacMessageKind.Report}));
    }

    [Fact]
    public async Task Delivery_survives_partial_inbox_failure_and_restart()
    {
        var history=new RacResearchCustodyHistory(dir);
        history.Record("UNAVAILABLE",Now);
        history.Record("CONSISTENT",Now.AddSeconds(1));
        var inbox=new Dictionary<Guid,RacAgentMessage>();
        bool fail=true;
        Task<bool> Save(RacAgentMessage m,CancellationToken ct)
        {
            RacAgentMessageStore.Validate(m);
            if(m.Recipient=="carlos" && fail)throw new IOException("simulated second inbox failure");
            return Task.FromResult(inbox.TryAdd(m.Id,m));
        }
        var first=new RacResearchCustodyAlertPublisher(history,dir,StreamId,Save);
        await Assert.ThrowsAsync<IOException>(()=>first.DeliverAsync(default));
        Assert.Single(inbox);
        Assert.False(File.Exists(Path.Combine(dir,"custody-alert-delivery.json")));
        fail=false;
        var restarted=new RacResearchCustodyAlertPublisher(history,dir,StreamId,Save);
        var result=await restarted.DeliverAsync(default);
        Assert.Equal(2,result.LastDelivered);
        Assert.Equal(2,result.EventsProcessed);
        Assert.False(result.TradingAuthorized);
        Assert.Equal(4,inbox.Count);
        Assert.Equal(0,(await restarted.DeliverAsync(default)).EventsProcessed);
        Assert.Equal(4,inbox.Count);
        Assert.Equal(2,inbox.Values.Count(x=>x.Recipient=="ana"));
        Assert.Equal(2,inbox.Values.Count(x=>x.Recipient=="carlos"));
    }

    [Fact]
    public async Task Retention_gap_is_rejected_without_sending()
    {
        var history=new RacResearchCustodyHistory(dir);
        for(int i=0;i<=RacResearchCustodyHistory.Capacity;i++)
            history.Record(i%2==0?"UNAVAILABLE":"CONSISTENT",Now.AddSeconds(i));
        int calls=0;
        var publisher=new RacResearchCustodyAlertPublisher(history,dir,StreamId,(m,ct)=>{calls++;return Task.FromResult(true);});
        await Assert.ThrowsAsync<InvalidDataException>(()=>publisher.DeliverAsync(default));
        Assert.Equal(0,calls);
    }

    [Fact]
    public async Task Cursor_requires_same_stream_and_retained_anchor()
    {
        var history=new RacResearchCustodyHistory(dir);
        history.Record("UNAVAILABLE",Now);
        Task<bool> Save(RacAgentMessage m,CancellationToken ct)=>Task.FromResult(true);
        var first=new RacResearchCustodyAlertPublisher(history,dir,StreamId,Save);
        await first.DeliverAsync(default);
        var other=new RacResearchCustodyAlertPublisher(history,dir,Guid.NewGuid(),Save);
        await Assert.ThrowsAsync<InvalidDataException>(()=>other.DeliverAsync(default));
        File.Delete(Path.Combine(dir,"custody-monitor-history.json"));
        await Assert.ThrowsAsync<InvalidDataException>(()=>first.DeliverAsync(default));
    }

    [Fact]
    public async Task Cancellation_prevents_new_delivery()
    {
        var history=new RacResearchCustodyHistory(dir);
        history.Record("UNAVAILABLE",Now);
        var publisher=new RacResearchCustodyAlertPublisher(history,dir,StreamId,(m,ct)=>throw new Exception("must not send"));
        using var cts=new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>publisher.DeliverAsync(cts.Token));
        Assert.False(File.Exists(Path.Combine(dir,"custody-alert-delivery.json")));
    }

    [Fact]
    public void Delivery_is_opt_in_and_requires_stable_stream_identity()
    {
        var cfg=new ConfigurationBuilder().AddInMemoryCollection().Build();
        var services=new ServiceCollection();
        services.AddRacResearchCustodyAlerts(cfg);
        Assert.Empty(services);
        cfg["ResearchCustody:AlertsEnabled"]="true";
        Assert.Throws<InvalidOperationException>(()=>services.AddRacResearchCustodyAlerts(cfg));
        cfg["ResearchCustody:HistoryEnabled"]="true";
        cfg["ResearchCustody:MonitorEnabled"]="true";
        cfg["ResearchCustody:StatusEnabled"]="true";
        cfg["ResearchCustody:HistoryDirectory"]=dir;
        Assert.Throws<InvalidOperationException>(()=>services.AddRacResearchCustodyAlerts(cfg));
        cfg["ResearchCustody:AlertStreamId"]=StreamId.ToString();
        services.AddRacResearchCustodyAlerts(cfg);
        Assert.Contains(services,x=>x.ServiceType==typeof(RacResearchCustodyAlertPublisher));
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task Isolated_sql_inboxes_store_notice_once_even_after_cursor_loss()
    {
        if(!OperatingSystem.IsWindows())return;
        var name="RAC_CUSTODY_ALERT_TEST_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+name+";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options))await db.Database.EnsureCreatedAsync();
            var store=new RacAgentMessageStore(new Factory(options));
            var history=new RacResearchCustodyHistory(dir);
            history.Record("UNAVAILABLE",Now);
            var publisher=new RacResearchCustodyAlertPublisher(history,dir,StreamId,store.SaveAsync);
            Assert.Equal(1,(await publisher.DeliverAsync(default)).EventsProcessed);
            // Simulate loss of cursor only in this temporary directory; stable IDs prevent duplicate rows.
            File.Delete(Path.Combine(dir,"custody-alert-delivery.json"));
            var restarted=new RacResearchCustodyAlertPublisher(history,dir,StreamId,store.SaveAsync);
            Assert.Equal(1,(await restarted.DeliverAsync(default)).EventsProcessed);
            var expected=new RacResearchCustodyNotice(StreamId,1,Now,"UNAVAILABLE");
            foreach(var recipient in new[]{"ana","carlos"})
            {
                var message=expected.BuildMessage(recipient);
                var row=Assert.Single(await store.ReadInboxAsync(recipient,message.CorrelationId,10,default));
                Assert.Equal(message.Id,row.Id);
                Assert.Equal("CustodyNotice",row.Kind);
                Assert.Equal("research-custody-monitor",row.Sender);
            }
            await using var verify=new RacDbContext(options);
            Assert.Equal(2,await verify.AgentMessages.CountAsync());
            Assert.Empty(await verify.AgentTasks.ToListAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}