using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyIncidentTests
{
    private static readonly DateTimeOffset Now=new(2026,12,21,12,0,0,TimeSpan.Zero);
    private static readonly Guid StreamId=new("25326b95-d04b-46c9-bef0-307b90c37771");
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {public RacDbContext CreateDbContext()=>new(options);}

    [Fact]
    public void Registration_requires_complete_chain_and_explicit_opt_in()
    {
        var cfg=new ConfigurationBuilder().AddInMemoryCollection().Build();
        var services=new ServiceCollection();
        services.AddRacResearchCustodyIncidents(cfg);
        Assert.DoesNotContain(services,x=>x.ServiceType==typeof(RacResearchCustodyIncidentInventory));
        cfg["ResearchCustody:IncidentsEnabled"]="true";
        Assert.Throws<InvalidOperationException>(()=>new ServiceCollection().AddRacResearchCustodyIncidents(cfg));
        foreach(var flag in new[]{"StatusEnabled","MonitorEnabled","HistoryEnabled","AlertsEnabled","ReceiptsEnabled","AdvisoryEnabled"})
            cfg["ResearchCustody:"+flag]="true";
        cfg["Specialists:AnaAdvisory:Enabled"]="true";
        cfg["ResearchCustody:AlertStreamId"]=StreamId.ToString();
        var enabled=new ServiceCollection();
        enabled.AddRacResearchCustodyIncidents(cfg);
        Assert.Contains(enabled,x=>x.ServiceType==typeof(RacResearchCustodyIncidentInventory));
    }

    [Fact]
    public async Task Isolated_sql_preserves_old_incident_after_recovery_and_detects_gaps_and_tampering()
    {
        if(!OperatingSystem.IsWindows())return;
        var name="RAC_CUSTODY_INCIDENT_TEST_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+name+";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            await using(var db=new RacDbContext(options))await db.Database.EnsureCreatedAsync();
            var factory=new Factory(options);
            var messages=new RacAgentMessageStore(factory);
            var receipts=new RacResearchCustodyReceiptStore(factory);
            var reader=new RacResearchCustodyIncidentInventory(factory,StreamId);
            Assert.Equal("NO_EVIDENCE",(await reader.ReadAsync(Now,default)).Integrity);
            var old=new RacResearchCustodyNotice(StreamId,1,Now.AddHours(-2),"UNAVAILABLE");
            var healthy=new RacResearchCustodyNotice(StreamId,2,Now.AddHours(-1),"CONSISTENT");
            foreach(var notice in new[]{old,healthy})
                foreach(var recipient in new[]{"ana","carlos"})
                {
                    var message=notice.BuildMessage(recipient);
                    await messages.SaveAsync(message,default);
                    await receipts.ConfirmAsync(message.Id,recipient,Now.AddMinutes(-1),default);
                }
            var inventory=await new RacResearchCustodyIncidentInventory(factory,StreamId).ReadAsync(Now,default);
            Assert.Equal("MATCHED",inventory.Integrity);
            Assert.Equal(2,inventory.ValidTransitions);
            var incident=Assert.Single(inventory.OpenIncidents);
            Assert.Equal(1,incident.Sequence);
            Assert.Equal("OPEN_HUMAN_REVIEW",incident.Status);
            Assert.Equal(2,incident.ValidNotices);
            Assert.Equal(2,incident.ValidReceipts);
            Assert.True(incident.HumanReviewRequired);
            Assert.False(incident.TradingAuthorized);
            Assert.False(inventory.TradingAuthorized);
            var advisory=new RacAnaCustodyEvidenceReview(factory,StreamId,
                ()=>new(2,healthy.ObservedUtc,"CONSISTENT",Now),reader);
            var input=new RacAnaAdvisoryResult("INCOMPLETE_REVIEW",["NO_EVIDENCE"],[]);
            var result=await advisory.ReviewAsync(input,Now,TimeSpan.FromMinutes(15),default);
            Assert.Equal("RISK_REVIEW_REQUIRED",result.Status);
            Assert.Contains("CUSTODY:OPEN_HISTORICAL_INCIDENTS",result.Reasons);
            Assert.All(incident.EvidenceIds,id=>Assert.Contains(id,result.EvidenceIds));
            Assert.False(result.TradingAuthorized);
            var gap=new RacResearchCustodyNotice(StreamId,4,Now.AddMinutes(-2),"CONSISTENT");
            await messages.SaveAsync(gap.BuildMessage("ana"),default);
            inventory=await reader.ReadAsync(Now,default);
            Assert.Equal("INCOMPLETE",inventory.Integrity);
            Assert.Equal(2,inventory.OpenIncidents.Length);
            await using(var db=new RacDbContext(options))
            {
                var receipt=await db.AgentMessages.SingleAsync(x=>x.Kind=="CustodyReceipt" && x.Recipient=="ana" &&
                    x.CorrelationId==old.BuildMessage("ana").CorrelationId);
                receipt.Content="{}";await db.SaveChangesAsync();
            }
            inventory=await reader.ReadAsync(Now,default);
            Assert.Equal("INCOMPLETE",inventory.Integrity);
            Assert.Equal(1,inventory.OpenIncidents.Single(x=>x.Sequence==1).ValidReceipts);
            await using(var db=new RacDbContext(options))
            {
                Assert.Equal(9,await db.AgentMessages.CountAsync());
                Assert.Empty(await db.AgentTasks.ToListAsync());
            }
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}