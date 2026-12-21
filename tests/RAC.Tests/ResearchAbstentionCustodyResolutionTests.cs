using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyResolutionTests
{
    private static readonly DateTimeOffset Now=new(2026,12,21,12,0,0,TimeSpan.Zero);
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {public RacDbContext CreateDbContext()=>new(options);}

    [Fact]
    public void Resolution_requires_separate_opt_in()
    {
        var cfg=new ConfigurationBuilder().AddInMemoryCollection().Build();
        var services=new ServiceCollection();
        services.AddRacResearchCustodyIncidents(cfg);
        Assert.DoesNotContain(services,x=>x.ServiceType==typeof(RacResearchCustodyResolutionStore));
        cfg["ResearchCustody:ResolutionsEnabled"]="true";
        Assert.Throws<InvalidOperationException>(()=>new ServiceCollection().AddRacResearchCustodyIncidents(cfg));
        foreach(var flag in new[]{"StatusEnabled","MonitorEnabled","HistoryEnabled","AlertsEnabled","ReceiptsEnabled","AdvisoryEnabled","IncidentsEnabled"})
            cfg["ResearchCustody:"+flag]="true";
        cfg["Specialists:AnaAdvisory:Enabled"]="true";
        cfg["ResearchCustody:AlertStreamId"]=Guid.NewGuid().ToString();
        var enabled=new ServiceCollection();
        enabled.AddRacResearchCustodyIncidents(cfg);
        Assert.Contains(enabled,x=>x.ServiceType==typeof(RacResearchCustodyResolutionStore));
    }

    [Fact]
    public async Task Isolated_sql_requires_human_and_recovery_binds_decision_and_reopens_on_tampering()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_CUSTODY_RESOLUTION_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            var reviewer=Guid.NewGuid();
            var viewer=Guid.NewGuid();
            await using(var db=new RacDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.AddRange(new RacUser{Id=reviewer,UserName="reviewer",NormalizedUserName="REVIEWER",PasswordHash="test",Role=RacRoles.RiskReviewer},
                    new RacUser{Id=viewer,UserName="viewer",NormalizedUserName="VIEWER",PasswordHash="test",Role=RacRoles.Viewer});
                await db.SaveChangesAsync();
            }
            var stream=Guid.NewGuid();
            var factory=new Factory(options);
            var reader=new RacResearchCustodyIncidentInventory(factory,stream,true);
            var store=new RacResearchCustodyResolutionStore(factory,reader);
            var messages=new RacAgentMessageStore(factory);
            var receipts=new RacResearchCustodyReceiptStore(factory);
            async Task Deliver(RacResearchCustodyNotice notice)
            {
                foreach(var recipient in new[]{"ana","carlos"})
                {
                    var message=notice.BuildMessage(recipient);
                    await messages.SaveAsync(message,default);
                    await receipts.ConfirmAsync(message.Id,recipient,Now.AddMinutes(-1),default);
                }
            }
            await Deliver(new(stream,1,Now.AddHours(-2),"UNAVAILABLE"));
            var incident=Assert.Single((await reader.ReadAsync(Now,default)).OpenIncidents);
            Assert.Null(incident.ResolutionDigest);
            const string justification="Recovery evidence reviewed.";
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ResolveAsync(incident.CorrelationId,new string('A',64),justification,reviewer,Now,default));
            await Deliver(new(stream,2,Now.AddHours(-1),"CONSISTENT"));
            incident=Assert.Single((await reader.ReadAsync(Now,default)).OpenIncidents);
            var digest=Assert.IsType<string>(incident.ResolutionDigest);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>store.ResolveAsync(incident.CorrelationId,digest,justification,viewer,Now,default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ResolveAsync(incident.CorrelationId,new string('A',64),justification,reviewer,Now,default));
            var decision=await store.ResolveAsync(incident.CorrelationId,digest,justification,reviewer,Now,default);
            Assert.False(decision.TradingAuthorized);
            Assert.False(decision.IndependentValidation);
            Assert.Equal(decision,await store.ResolveAsync(incident.CorrelationId,digest,justification,reviewer,Now.AddSeconds(1),default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.ResolveAsync(incident.CorrelationId,digest,"Changed justification.",reviewer,Now,default));
            var snapshot=await new RacResearchCustodyIncidentInventory(factory,stream,true).ReadAsync(Now,default);
            Assert.Empty(snapshot.OpenIncidents);
            Assert.Equal(decision,Assert.Single(snapshot.ResolvedIncidents));
            Assert.Single((await new RacResearchCustodyIncidentInventory(factory,stream).ReadAsync(Now,default)).OpenIncidents);
            await using(var db=new RacDbContext(options))
            {
                var row=await db.AgentMessages.SingleAsync(x=>x.Kind=="CustodyResolution");
                row.Content=row.Content.Replace(justification,"Tampered justification.");
                await db.SaveChangesAsync();
                Assert.Equal(9,await db.AgentMessages.CountAsync());
                Assert.Empty(await db.AgentTasks.ToListAsync());
            }
            snapshot=await reader.ReadAsync(Now,default);
            Assert.Equal("INCOMPLETE",snapshot.Integrity);
            Assert.Single(snapshot.OpenIncidents);
            Assert.Empty(snapshot.ResolvedIncidents);
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}