using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Application;
using RAC.Infrastructure;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyReceiptTests
{
    private static readonly DateTimeOffset Now=new(2026,12,20,0,0,0,TimeSpan.Zero);
    private static readonly Guid StreamId=new("3962e3f3-45d3-4d55-a1fd-07aa28207d9b");
    private static RacAgentMessage Notice(string recipient,long sequence=1)=>
        new RacResearchCustodyNotice(StreamId,sequence,Now,"UNAVAILABLE").BuildMessage(recipient);

    [Fact]
    public void Receipt_identity_binds_notice_recipient_and_is_not_approval()
    {
        var notice=Notice("ana");
        var receipt=RacResearchCustodyReceipt.FromNotice(notice);
        var message=receipt.BuildMessage(Now.AddSeconds(1));
        Assert.Equal(message.Id,receipt.BuildMessage(Now.AddSeconds(2)).Id);
        Assert.NotEqual(message.Id,RacResearchCustodyReceipt.FromNotice(Notice("carlos")).BuildMessage(Now).Id);
        Assert.Equal(notice.CorrelationId,message.CorrelationId);
        Assert.Equal("research-custody-reader",message.Sender);
        Assert.Equal("CustodyReceipt",RacAgentMessageStore.Validate(message).Kind);
        using var doc=JsonDocument.Parse(message.Content);
        Assert.True(doc.RootElement.GetProperty("AutomatedRead").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("HumanReviewRequired").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("TradingAuthorized").GetBoolean());
        Assert.Throws<ArgumentException>(()=>RacResearchCustodyReceipt.FromNotice(notice with{Id=Guid.NewGuid()}));
        Assert.Throws<ArgumentException>(()=>RacAgentMessageStore.Validate(message with{Recipient="carlos"}));
        Assert.Throws<ArgumentException>(()=>RacAgentMessageStore.Validate(message with{Sender="ana"}));
        Assert.Throws<ArgumentException>(()=>RacAgentMessageStore.Validate(message with{Content=message.Content.Replace("\"TradingAuthorized\":false","\"TradingAuthorized\":true")}));
        Assert.Throws<ArgumentException>(()=>RacAgentMessageStore.Validate(message with{Id=Guid.NewGuid()}));
    }

    [Fact]
    public async Task Registration_is_off_by_default_and_route_is_get_only_authorized()
    {
        var cfg=new ConfigurationBuilder().AddInMemoryCollection().Build();
        var services=new ServiceCollection();
        services.AddRacResearchCustodyReceipts(cfg);
        Assert.Empty(services);
        cfg["ResearchCustody:ReceiptsEnabled"]="true";
        Assert.Throws<InvalidOperationException>(()=>services.AddRacResearchCustodyReceipts(cfg));
        foreach(var flag in new[]{"AlertsEnabled","HistoryEnabled","MonitorEnabled","StatusEnabled"})cfg["ResearchCustody:"+flag]="true";
        services.AddRacResearchCustodyReceipts(cfg);
        Assert.Contains(services,x=>x.ServiceType==typeof(RacResearchCustodyReceiptStore));
        var builder=WebApplication.CreateBuilder();
        await using var app=builder.Build();
        app.MapRacResearchCustodyReceipts();
        var route=Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>());
        Assert.Equal("RacRiskReviewer",route.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(new[]{"GET"},route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
    }

    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task Isolated_sql_receipts_confirm_each_inbox_once_and_reject_forgery()
    {
        if(!OperatingSystem.IsWindows())return;
        var name="RAC_CUSTODY_RECEIPT_TEST_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+name+";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options))await db.Database.EnsureCreatedAsync();
            var factory=new Factory(options);
            var messages=new RacAgentMessageStore(factory);
            var receipts=new RacResearchCustodyReceiptStore(factory);
            var ana=Notice("ana");var carlos=Notice("carlos");var second=Notice("ana",2);
            foreach(var notice in new[]{ana,carlos,second})Assert.True(await messages.SaveAsync(notice,default));
            Assert.Equal("PENDING",(await receipts.ReadStatusAsync(ana.Id,Now,default))!.State);
            Assert.Null(await receipts.ReadStatusAsync(Guid.NewGuid(),Now,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>receipts.ConfirmAsync(ana.Id,"carlos",Now,default));
            await Assert.ThrowsAsync<InvalidDataException>(()=>receipts.ConfirmAsync(ana.Id,"ana",Now.AddSeconds(-1),default));
            await Assert.ThrowsAsync<ArgumentException>(()=>messages.SaveAsync(RacResearchCustodyReceipt.FromNotice(ana).BuildMessage(Now),default));
            Assert.Equal(1,await receipts.ProcessPendingAsync("ana",1,Now.AddSeconds(1),default));
            Assert.Equal(1,await receipts.ProcessPendingAsync("ana",50,Now.AddSeconds(2),default));
            Assert.Equal(1,await receipts.ProcessPendingAsync("carlos",50,Now.AddSeconds(2),default));
            var reopened=new RacResearchCustodyReceiptStore(factory);
            Assert.Equal(0,await reopened.ProcessPendingAsync("ana",50,Now.AddSeconds(3),default));
            Assert.False(await reopened.ConfirmAsync(ana.Id,"ana",Now.AddSeconds(3),default));
            var status=(await reopened.ReadStatusAsync(ana.Id,Now.AddSeconds(4),default))!;
            Assert.Equal("TECHNICALLY_READ",status.State);
            Assert.True(status.HumanReviewRequired);
            Assert.False(status.TradingAuthorized);
            Assert.NotNull(status.ProcessedUtc);
            await using(var db=new RacDbContext(options))
            {
                Assert.Equal(3,await db.AgentMessages.CountAsync(x=>x.Kind=="CustodyReceipt"));
                Assert.Empty(await db.AgentTasks.ToListAsync());
                var row=await db.AgentMessages.SingleAsync(x=>x.Kind=="CustodyReceipt" && x.CorrelationId==ana.CorrelationId && x.Recipient=="ana");
                row.Content="{}";
                await db.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<InvalidDataException>(()=>reopened.ReadStatusAsync(ana.Id,Now.AddSeconds(4),default));
            await Assert.ThrowsAsync<InvalidDataException>(()=>reopened.ConfirmAsync(ana.Id,"ana",Now.AddSeconds(4),default));
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}