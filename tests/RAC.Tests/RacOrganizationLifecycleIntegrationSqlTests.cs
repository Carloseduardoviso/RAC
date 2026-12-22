using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RAC.Api.Security;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace RAC.Tests;

public sealed class RacOrganizationLifecycleIntegrationSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [Fact]
    public async Task IsolatedLifecycleRetainsEvidenceAndBlocksExecutionThroughRecovery()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_ORG_LIFECYCLE_INTEGRATION_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using var db=factory.CreateDbContext();
            await db.GetService<IMigrator>().MigrateAsync("20261222192054_OrganizationLeadershipProposalEvidence");
            var departments=new RacOrganizationDepartmentStore(factory);
            Assert.True(await departments.CreateAsync("quant-planning","Quant planning",new[]{"LEAD_QUANTITATIVE"},default));
            var demand=new RacOrganizationLeadershipDemandArchive(factory);
            var firstDemand=await demand.RecordAsync(1,10,default);
            var request=new RacOrganizationLeadershipProposalReader.Request("virtual-cycle-lead","Cycle leader","LEAD_QUANTITATIVE",
                "quant-planning","rebeca",1,10,firstDemand.EvidenceSha256);
            var proposalArchive=new RacOrganizationLeadershipProposalArchive(factory);
            var proposed=await proposalArchive.RecordAsync(request,default);
            var lifecycle=new RacOrganizationLifecycleReviewReader(factory);
            var fresh=await lifecycle.InspectAsync(proposed.Proposal.ProposalSha256,default);
            Assert.Equal("CURRENT_PROPOSAL_ONLY",fresh.Status);
            Assert.Equal("NOT_REGISTERED",fresh.MemberState);
            Assert.Equal("EXECUTOR_HOMOLOGATION_REQUIRED",fresh.TrainingPlan.Status);
            Assert.Empty(fresh.Exercise.Modules);
            Assert.False(fresh.RegistrationAuthorized);
            Assert.False(fresh.ExecutionAuthorized);
            Assert.False(fresh.ActivationAuthorized);
            Assert.False(fresh.TradingAuthorized);

            const string pendingId="virtual-cycle-audit";
            var provisioning=new RacOrganizationProvisioningStore(factory);
            Assert.True(await provisioning.RegisterAsync(pendingId,"Cycle audit","AUDIT",default));
            var training=new RacOrganizationTrainingReader(factory,TimeProvider.System);
            var pending=Assert.Single(await training.ReadPlansAsync(default),x=>x.Plan.MemberId==pendingId);
            Assert.Equal("PENDING_HOMOLOGATION",pending.MemberState);
            var exercise=RacOrganizationTrainingExercise.Run(pending.Plan);
            Assert.True(RacOrganizationTrainingExercise.Verify(pending.Plan,exercise));
            Assert.False(exercise.AgentExecutionVerified);
            Assert.False(exercise.TrainingApproved);
            Assert.False(exercise.ActivationAuthorized);
            var stale=await lifecycle.InspectAsync(proposed.Proposal.ProposalSha256,default);
            Assert.Equal("STALE_DEMAND",stale.Status);
            Assert.Equal("NOT_REGISTERED",stale.MemberState);
            Assert.NotEqual(stale.CurrentDemandSha256,stale.ArchivedDemandSha256);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>proposalArchive.RecordAsync(request,default));

            // Negative declaration fixture only; never use the simulation digest as agent evidence.
            var reviewer=new RacUser{UserName="cycle-review-fixture",NormalizedUserName="CYCLE-REVIEW-FIXTURE",
                PasswordHash="synthetic-fixture",Role=RacRoles.RiskReviewer};
            db.Users.Add(reviewer);await db.SaveChangesAsync();
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{
                new Claim(ClaimTypes.NameIdentifier,reviewer.Id.ToString("D")),new Claim(ClaimTypes.Name,reviewer.UserName),
                new Claim(ClaimTypes.Role,reviewer.Role)},"isolated-negative-fixture"));
            var negativeDigest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("NEGATIVE_DECLARATION_FIXTURE_ONLY")));
            var observation=new RacOrganizationTrainingPolicy.Observation(pending.Plan.RequiredModules[0],negativeDigest,false,
                DateTimeOffset.UtcNow.AddSeconds(-1),pending.Plan.PlanId);
            var assessments=new RacOrganizationTrainingAssessmentStore(factory,TimeProvider.System);
            var declaration=await assessments.RecordAsync(principal,pendingId,[observation],default);
            Assert.Equal("DECLARED_UNVERIFIED",declaration.VerificationStatus);
            Assert.Equal("RETRAINING_REQUIRED",declaration.AssessmentStatus);
            Assert.False(declaration.ActivationAuthorized);

            var tasks=new RacAgentTaskStore(factory);
            await Assert.ThrowsAsync<ArgumentException>(()=>tasks.ClaimAsync(pendingId,default));
            var delegation=RacAgentDelegationPreflight.Evaluate(new("fixture-task","fixture-scope",
                new("ana","COORDINATION"),new(pendingId,"AUDIT"),new("carlos","RISK"),
                RacAgentCompetencies.CollectiveReview,DateTimeOffset.UtcNow.AddMinutes(5)),DateTimeOffset.UtcNow);
            Assert.Equal("UNKNOWN_IDENTITY",delegation.Reason);
            Assert.False(delegation.GrantsPermission);
            Assert.False(delegation.CanSubmitForReview);

            var drain=new RacOrganizationDrainReader(factory);
            var queued=await tasks.EnqueueAsync("rebeca","daniel","ISOLATED_CYCLE_FIXTURE",default);
            var claimed=await tasks.ClaimAsync("daniel",default);
            Assert.NotNull(claimed);
            Assert.Equal(queued.Id,claimed.Id);
            Assert.Equal("DRAIN_REQUIRED",(await drain.ReadAsync("daniel",default)).Decision.State);
            // Force a lease expiry in this disposable database, rather than waiting.
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE rac.AgentTasks SET LeaseUntilUtc={DateTimeOffset.UtcNow.AddMinutes(-1)} WHERE Id={queued.Id}");
            Assert.Equal(1,await tasks.RecoverExpiredAsync(default));
            Assert.Equal(0,await tasks.RecoverExpiredAsync(default));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>tasks.FinishAsync(queued.Id,"daniel",claimed.LeaseId!.Value,false,default));
            var recovered=await tasks.ClaimAsync("daniel",default);
            Assert.NotNull(recovered);
            Assert.NotEqual(claimed.LeaseId,recovered.LeaseId);
            var failed=await tasks.FinishAsync(queued.Id,"daniel",recovered.LeaseId!.Value,false,default);
            Assert.Equal(RacTaskStatus.Failed,failed.Status);
            var drained=await drain.ReadAsync("daniel",default);
            Assert.Equal("DEACTIVATION_REVIEW",drained.Decision.State);
            Assert.False(drained.DeactivationAuthorized);
            Assert.Equal("ESSENTIAL_REVIEW_REQUIRED",(await drain.ReadAsync("carlos",default)).Decision.State);

            db.PaperAccounts.Add(new PaperAccount{Id=1,Running=false});
            db.PaperPositions.Add(new PaperPosition{Symbol="BTCUSDT",Quantity=1m,EntryPriceBrl=10m,LastPriceBrl=10m});
            await db.SaveChangesAsync();
            var held=await drain.ReadAsync("market-btc",default);
            Assert.Equal("OPEN_POSITIONS",held.Decision.State);
            Assert.False(held.DeactivationAuthorized);
            Assert.Equal(1,held.OpenPositions);

            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.GetService<IMigrator>().MigrateAsync("20261222184309_OrganizationTrainingAssessmentAudit"));
            var final=await lifecycle.InspectAsync(proposed.Proposal.ProposalSha256,default);
            Assert.Equal("STALE_DEMAND",final.Status);
            Assert.Equal("PENDING_HOMOLOGATION",(await db.OrganizationMembers.AsNoTracking().SingleAsync(x=>x.Id==pendingId)).State);
            Assert.False(await db.OrganizationMembers.AnyAsync(x=>x.Id==request.Id));
            Assert.Equal(22,await db.OrganizationMembers.CountAsync());
            Assert.Equal(1,await db.OrganizationLeadershipProposalEvidence.CountAsync());
            Assert.Equal(1,await db.OrganizationTrainingAssessments.CountAsync());
            Assert.False(await db.OrganizationComputeReservations.AnyAsync());
            Assert.False(await db.AgentCredentials.AnyAsync(x=>x.AgentId==pendingId||x.AgentId==request.Id));
            Assert.False(await db.Orders.AnyAsync());Assert.False(await db.TestnetOrders.AnyAsync());
            Assert.Equal(1,await db.PaperPositions.CountAsync());
        }
        finally{await using var cleanup=factory.CreateDbContext();await cleanup.Database.EnsureDeletedAsync();}
    }
}
