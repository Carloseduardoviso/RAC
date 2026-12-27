using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace RAC.Tests;

public sealed class RacOrganizationSuccessionReaderSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task CurrentSqlEvidenceConstrainsSuccessionAndNeverChangesHierarchyOrPermissions()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_SUCCESSION_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.Database.MigrateAsync();
            var reader=new RacOrganizationSuccessionReader(factory);
            const string pending="virtual-audit-pending";
            var provisioning=new RacOrganizationProvisioningStore(factory);
            Assert.True(await provisioning.RegisterAsync(pending,"Pending audit","AUDIT",default));
            Assert.Equal("SUCCESSOR_STATE_NOT_ELIGIBLE",(await reader.ReadAsync("miguel",pending,default)).Reason);
            Assert.Equal("SUCCESSOR_ROLE_OR_ASSET_MISMATCH",(await reader.ReadAsync("miguel","daniel",default)).Reason);
            Assert.Equal("ESSENTIAL_REVIEW_REQUIRED",(await reader.ReadAsync("carlos","miguel",default)).Reason);
            Assert.Equal("DISTINCT_SUCCESSOR_REQUIRED",(await reader.ReadAsync("miguel","miguel",default)).Reason);

            // REGISTERED fixtures are planning identities only (no ACTIVE state or credentials).
            var outgoing=new RacOrganizationMember{Id="virtual-audit-outgoing",Name="Outgoing fixture",Role="AUDIT",
                ReportsTo="carlos",State="REGISTERED",CreatedUtc=DateTimeOffset.UtcNow};
            var candidate=new RacOrganizationMember{Id="virtual-audit-candidate",Name="Candidate fixture",Role="AUDIT",
                ReportsTo="carlos",State="REGISTERED",CreatedUtc=DateTimeOffset.UtcNow};
            var child=new RacOrganizationMember{Id="virtual-audit-child",Name="Child fixture",Role="AUDIT",
                ReportsTo=outgoing.Id,State="REGISTERED",CreatedUtc=DateTimeOffset.UtcNow};
            var wrongScope=new RacOrganizationMember{Id="virtual-audit-other-scope",Name="Other scope fixture",Role="AUDIT",
                ReportsTo="rebeca",State="REGISTERED",CreatedUtc=DateTimeOffset.UtcNow};
            db.OrganizationMembers.AddRange(outgoing,candidate,child,wrongScope);await db.SaveChangesAsync();

            // Same role alone cannot displace the founding risk reporting boundary.
            var crossScope=await reader.ReadAsync(outgoing.Id,wrongScope.Id,default);
            Assert.Equal("SUCCESSION_SUPERVISOR_SCOPE_MISMATCH",crossScope.Reason);
            Assert.Empty(crossScope.ProposedReassignments);
            Assert.False(crossScope.MemoryContinuityVerified);
            Assert.False(crossScope.SuccessorHomologated);
            Assert.False(crossScope.TransferAuthorized);
            Assert.False(crossScope.ActivationAuthorized);
            Assert.False(crossScope.DeactivationAuthorized);
            Assert.False(crossScope.TradingAuthorized);
            Assert.Equal(outgoing.Id,(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==child.Id)).ReportsTo);
            Assert.Equal("rebeca",(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==wrongScope.Id)).ReportsTo);

            var cycle=await reader.ReadAsync(outgoing.Id,child.Id,default);
            Assert.Equal("SUCCESSION_GRAPH_INVALID",cycle.Reason);
            Assert.Empty(cycle.ProposedReassignments);
            var continuity=await reader.ReadAsync(outgoing.Id,candidate.Id,default);
            Assert.Equal("CONTINUITY_EVIDENCE_REQUIRED",continuity.Reason);
            var proposed=Assert.Single(continuity.ProposedReassignments);
            Assert.Equal(child.Id,proposed.MemberId);
            Assert.Equal(outgoing.Id,proposed.PreviousSupervisorId);
            Assert.Equal(candidate.Id,proposed.ProposedSupervisorId);
            Assert.False(continuity.MemoryContinuityVerified);
            Assert.False(continuity.SuccessorHomologated);
            Assert.False(continuity.TransferAuthorized);
            Assert.False(continuity.DeactivationAuthorized);
            Assert.False(continuity.TradingAuthorized);
            Assert.Equal(continuity.EvidenceSha256,(await reader.ReadAsync(outgoing.Id,candidate.Id,default)).EvidenceSha256);

            // Authenticated negative declaration is not proof of training or readiness.
            var reviewer=new RacUser{UserName="succession-fixture",NormalizedUserName="SUCCESSION-FIXTURE",
                PasswordHash="synthetic-fixture",Role=RacRoles.RiskReviewer};
            db.Users.Add(reviewer);await db.SaveChangesAsync();
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{
                new Claim(ClaimTypes.NameIdentifier,reviewer.Id.ToString("D")),new Claim(ClaimTypes.Name,reviewer.UserName),
                new Claim(ClaimTypes.Role,reviewer.Role)},"isolated-negative-fixture"));
            var plan=RacOrganizationTrainingPolicy.Create(candidate.Id,candidate.Role);
            var marker=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("SUCCESSION_NEGATIVE_FIXTURE")));
            var receipt=await new RacOrganizationTrainingAssessmentStore(factory,TimeProvider.System).RecordAsync(principal,candidate.Id,
                [new RacOrganizationTrainingPolicy.Observation(plan.RequiredModules[0],marker,false,DateTimeOffset.UtcNow.AddSeconds(-1),plan.PlanId)],default);
            Assert.Equal("DECLARED_UNVERIFIED",receipt.VerificationStatus);
            var retraining=await reader.ReadAsync(outgoing.Id,candidate.Id,default);
            Assert.Equal("CONTINUITY_EVIDENCE_REQUIRED",retraining.Reason);
            Assert.Equal(1,retraining.TrainingDeclarationCount);
            Assert.Equal("RETRAINING_REQUIRED",retraining.LatestTrainingDeclarationStatus);
            Assert.False(retraining.SuccessorHomologated);
            Assert.NotEqual(continuity.EvidenceSha256,retraining.EvidenceSha256);

            db.AgentTasks.Add(new RacAgentTaskRecord{Id=Guid.NewGuid(),Leader="carlos",Specialist=outgoing.Id,
                Description="SUCCESSION_FIXTURE",Status="Pending",UpdatedUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            var blocked=await reader.ReadAsync(outgoing.Id,candidate.Id,default);
            Assert.Equal("DRAIN_REQUIRED",blocked.Reason);
            Assert.Equal(1,blocked.Outgoing.PendingTasks);
            Assert.Equal(1,blocked.History.TaskCount);
            Assert.Empty(blocked.ProposedReassignments);
            Assert.False(blocked.TransferAuthorized);
            Assert.NotEqual(retraining.EvidenceSha256,blocked.EvidenceSha256);

            Assert.True(await provisioning.RegisterAsync("virtual-paper-btc-pending","BTC pending","PAPER_TRADING",default,"BTC"));
            db.PaperAccounts.Add(new PaperAccount{Id=1,Running=false});
            db.PaperPositions.Add(new PaperPosition{Symbol="BTCUSDT",Quantity=1m,EntryPriceBrl=10m,LastPriceBrl=10m});
            await db.SaveChangesAsync();
            var open=await reader.ReadAsync("market-btc","virtual-paper-btc-pending",default);
            Assert.Equal("OPEN_POSITIONS",open.Reason);
            Assert.Equal(1,open.Outgoing.OpenPositions);
            Assert.False(open.DeactivationAuthorized);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>reader.ReadAsync("MIGUEL",candidate.Id,default));
            Assert.Equal(outgoing.Id,(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==child.Id)).ReportsTo);
            Assert.Equal("REGISTERED",(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==outgoing.Id)).State);
            Assert.Equal("REGISTERED",(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==candidate.Id)).State);
            Assert.Equal("PENDING_HOMOLOGATION",(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==pending)).State);
            Assert.False(await db.AgentCredentials.AnyAsync(x=>x.AgentId==candidate.Id||x.AgentId==pending));
            Assert.False(await db.OrganizationComputeReservations.AnyAsync());
            Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
            Assert.Equal(1,await db.PaperPositions.CountAsync());
        }
        finally{await using var cleanup=factory.CreateDbContext();await cleanup.Database.EnsureDeletedAsync();}
    }
}
