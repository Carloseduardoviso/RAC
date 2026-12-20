using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyAdvisoryTests
{
    private static readonly DateTimeOffset Now=new(2026,12,20,18,0,0,TimeSpan.Zero);
    private static readonly Guid StreamId=new("25326b95-d04b-46c9-bef0-307b90c37771");
    private static readonly TimeSpan Window=TimeSpan.FromMinutes(15);
    private static readonly RacAnaAdvisoryResult Input=new("INCOMPLETE_REVIEW",["NO_EVIDENCE"],[]);
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {public RacDbContext CreateDbContext()=>new(options);}

    [Fact]
    public async Task Missing_or_stale_monitor_is_fail_closed_without_db_access()
    {
        var factory=new Factory(new DbContextOptionsBuilder<RacDbContext>().Options);
        foreach(var anchor in new RacAnaCustodyEvidenceReview.Anchor?[]
            {null,new(1,Now.AddHours(-1),"CONSISTENT",Now.AddMinutes(-16)),new(1,Now,"CONSISTENT",Now.AddSeconds(1))})
        {
            var result=await new RacAnaCustodyEvidenceReview(factory,StreamId,()=>anchor).ReviewAsync(Input,Now,Window,default);
            Assert.Equal("RISK_REVIEW_REQUIRED",result.Status);
            Assert.Contains("CUSTODY:CURRENT_MONITOR_UNAVAILABLE",result.Reasons);
            Assert.False(result.TradingAuthorized);
        }
    }

    [Fact]
    public void Registration_requires_separate_opt_in_and_complete_chain()
    {
        var cfg=new ConfigurationBuilder().AddInMemoryCollection().Build();
        cfg["Specialists:AnaAdvisory:Enabled"]="true";
        var services=new ServiceCollection();
        services.AddRacAnaAdvisory(cfg);
        Assert.DoesNotContain(services,x=>x.ServiceType==typeof(RacAnaCustodyEvidenceReview));
        cfg["ResearchCustody:AdvisoryEnabled"]="true";
        Assert.Throws<InvalidOperationException>(()=>new ServiceCollection().AddRacAnaAdvisory(cfg));
        foreach(var flag in new[]{"StatusEnabled","MonitorEnabled","HistoryEnabled","AlertsEnabled","ReceiptsEnabled"})
            cfg["ResearchCustody:"+flag]="true";
        cfg["ResearchCustody:AlertStreamId"]=StreamId.ToString();
        var enabled=new ServiceCollection();
        enabled.AddRacAnaAdvisory(cfg);
        Assert.Contains(enabled,x=>x.ServiceType==typeof(RacAnaCustodyEvidenceReview));
    }

    [Fact]
    public async Task Isolated_sql_reconciles_pair_and_receipts_without_upgrading_advisory_or_creating_tasks()
    {
        if(!OperatingSystem.IsWindows())return;
        var name="RAC_CUSTODY_ADVISORY_TEST_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+name+";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options))await db.Database.EnsureCreatedAsync();
            var factory=new Factory(options);
            var messages=new RacAgentMessageStore(factory);
            var receipts=new RacResearchCustodyReceiptStore(factory);
            var initial=new RacResearchCustodyNotice(StreamId,1,Now.AddHours(-1),"CONSISTENT");
            RacAnaCustodyEvidenceReview.Anchor anchor=new(1,initial.ObservedUtc,initial.State,Now);
            var reader=new RacAnaCustodyEvidenceReview(factory,StreamId,()=>anchor);
            var result=await reader.ReviewAsync(Input,Now,Window,default);
            Assert.Contains("CUSTODY:CURRENT_TRANSITION_NOT_DELIVERED",result.Reasons);
            Assert.Equal("RISK_REVIEW_REQUIRED",result.Status);
            var ana=initial.BuildMessage("ana");var carlos=initial.BuildMessage("carlos");
            await messages.SaveAsync(ana,default);
            result=await reader.ReviewAsync(Input,Now,Window,default);
            Assert.Contains("CUSTODY:INCOMPLETE_OR_CONFLICTING_NOTICE_PAIR",result.Reasons);
            await messages.SaveAsync(carlos,default);
            result=await reader.ReviewAsync(Input,Now,Window,default);
            Assert.Contains("CUSTODY:TECHNICAL_RECEIPT_PENDING",result.Reasons);
            await receipts.ConfirmAsync(ana.Id,"ana",Now.AddMinutes(-1),default);
            await receipts.ConfirmAsync(carlos.Id,"carlos",Now.AddMinutes(-1),default);
            result=await reader.ReviewAsync(Input,Now,Window,default);
            Assert.Equal(Input.Status,result.Status);
            Assert.Contains("CUSTODY:TECHNICAL_EVIDENCE_MATCHED",result.Reasons);
            Assert.Contains("CUSTODY:HUMAN_REVIEW_REQUIRED",result.Reasons);
            Assert.Contains(ana.Id,result.EvidenceIds);
            Assert.Contains(carlos.Id,result.EvidenceIds);
            Assert.Equal(4,result.EvidenceIds.Count);
            Assert.False(result.TradingAuthorized);
            var integrated=await new RacAnaRecentReview(factory,custody:reader).ReviewAsync(Now,Window,default);
            Assert.Contains("CUSTODY:TECHNICAL_EVIDENCE_MATCHED",integrated.Reasons);
            Assert.Equal("INCOMPLETE_REVIEW",integrated.Status);
            foreach(var n in new[]{
                new RacResearchCustodyNotice(StreamId,2,Now.AddMinutes(-3),"UNAVAILABLE"),
                new RacResearchCustodyNotice(StreamId,3,Now.AddMinutes(-2),"CONSISTENT")})
            {
                foreach(var recipient in new[]{"ana","carlos"})
                {
                    var message=n.BuildMessage(recipient);
                    await messages.SaveAsync(message,default);
                    await receipts.ConfirmAsync(message.Id,recipient,Now.AddMinutes(-1),default);
                }
                anchor=new(n.Sequence,n.ObservedUtc,n.State,Now);
            }
            result=await reader.ReviewAsync(Input,Now,Window,default);
            Assert.Equal("RISK_REVIEW_REQUIRED",result.Status);
            Assert.Contains("CUSTODY:RECENT_UNAVAILABLE",result.Reasons);
            Assert.False(result.TradingAuthorized);
            await using(var db=new RacDbContext(options))
            {
                var stored=await db.AgentMessages.SingleAsync(x=>x.Kind=="CustodyReceipt" && x.Recipient=="ana" &&
                    x.CorrelationId==new RacResearchCustodyNotice(StreamId,3,Now.AddMinutes(-2),"CONSISTENT").BuildMessage("ana").CorrelationId);
                stored.Content="{}";await db.SaveChangesAsync();
                Assert.Empty(await db.AgentTasks.ToListAsync());
                Assert.Equal(12,await db.AgentMessages.CountAsync());
            }
            result=await reader.ReviewAsync(Input,Now,Window,default);
            Assert.Contains("CUSTODY:INVALID_RECEIPT",result.Reasons);
            Assert.Equal("RISK_REVIEW_REQUIRED",result.Status);
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}