using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
using RAC.Api.Services;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class PaperRecoveryDecisionServiceTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task Reviewer_can_record_recommendation_without_changing_locked_account()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = Options();
        try
        {
            await using (var db = new RacDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.PaperAccounts.Add(new PaperAccount { Id = 1, Running = false,
                    RiskLocked = true, RiskReason = "Falha de rede; revisão obrigatória.", CashBrl = 79m });
                await db.SaveChangesAsync();
            }
            var principal = Principal(RacRoles.RiskReviewer);
            var service = new PaperRecoveryDecisionService(new Factory(options), Authorization());
            string version;
            await using (var db = new RacDbContext(options))
                version = Convert.ToBase64String((await db.PaperAccounts.AsNoTracking().SingleAsync()).RowVersion);

            await service.RecordAsync(principal,
                new("REQUEST_RECOVERY_REVIEW", "Evidências revisadas; solicito avaliação independente.", version),
                CancellationToken.None);

            await using var verify = new RacDbContext(options);
            var account = await verify.PaperAccounts.AsNoTracking().SingleAsync();
            Assert.True(account.RiskLocked);
            Assert.False(account.Running);
            Assert.Equal(79m, account.CashBrl);
            var audit = await verify.AuditEvents.SingleAsync();
            Assert.Equal("PAPER_RECOVERY_DECISION", audit.EventType);
            Assert.Contains("REQUEST_RECOVERY_REVIEW", audit.Description);
            using var payload = System.Text.Json.JsonDocument.Parse(audit.Description);
            Assert.False(payload.RootElement.GetProperty("unlockPermitted").GetBoolean());
            Assert.False(payload.RootElement.GetProperty("executionAuthorized").GetBoolean());
            Assert.Equal("reviewer-test",payload.RootElement.GetProperty("reviewer").GetString());
            Assert.False(string.IsNullOrWhiteSpace(payload.RootElement.GetProperty("reviewerId").GetString()));
            Assert.Equal(1,payload.RootElement.GetProperty("accountId").GetInt32());
            Assert.False(payload.RootElement.GetProperty("paperRunning").GetBoolean());
            Assert.True(payload.RootElement.GetProperty("paperRiskLocked").GetBoolean());
            Assert.False(payload.RootElement.GetProperty("testnetEnabled").GetBoolean());
            Assert.Equal(0,payload.RootElement.GetProperty("testnetOrders").GetInt32());
            Assert.Equal(0,payload.RootElement.GetProperty("positions").GetArrayLength());
            Assert.Equal(version, Convert.ToBase64String(account.RowVersion));
            verify.AuditEvents.Add(new AuditEvent { EventType = "PAPER_RISK_LOCK", Description = "Original incident", CreatedUtc = DateTimeOffset.UtcNow.AddDays(-1) });
            await verify.SaveChangesAsync();
            for (var i = 0; i < 5; i++)
                await service.RecordAsync(principal,
                    new("KEEP_LOCKED", "Preserve lock pending independent review " + i + ".", version),
                    CancellationToken.None);
            var dossier = await new PaperRiskReviewService(new Factory(options)).SnapshotAsync(CancellationToken.None);
            Assert.Contains(dossier.Incidents, x => x.Type == "PAPER_RISK_LOCK" && x.Description == "Original incident");
            Assert.Equal(5, dossier.Incidents.Count(x => x.Type == "PAPER_RECOVERY_DECISION"));
            Assert.False(dossier.UnlockPermitted);
            Assert.True(dossier.PaperRiskLocked);
            Assert.False(dossier.PaperRunning);
            Assert.Empty(await verify.TestnetOrders.ToArrayAsync());
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task Unauthorized_invalid_justification_and_stale_snapshot_are_rejected()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = Options();
        try
        {
            await using (var db = new RacDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.PaperAccounts.Add(new PaperAccount { Id = 1, Running = false, RiskLocked = true });
                await db.SaveChangesAsync();
            }
            var service = new PaperRecoveryDecisionService(new Factory(options), Authorization());
            string version;
            await using (var db = new RacDbContext(options))
                version = Convert.ToBase64String((await db.PaperAccounts.AsNoTracking().SingleAsync()).RowVersion);
            var decision = new PaperRecoveryDecisionService.Decision("KEEP_LOCKED",
                "Manter bloqueio até concluir investigação independente.", version);

            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RecordAsync(
                Principal(RacRoles.Operator), decision, CancellationToken.None));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RecordAsync(
                new ClaimsPrincipal(new ClaimsIdentity()), decision, CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => service.RecordAsync(
                Principal(RacRoles.RiskReviewer), decision with { Justification = "curta" }, CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => service.RecordAsync(
                Principal(RacRoles.RiskReviewer), decision with { Recommendation = "UNLOCK" }, CancellationToken.None));

            await using (var db = new RacDbContext(options))
            {
                var account = await db.PaperAccounts.SingleAsync();
                account.CashBrl = 78m;
                await db.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RecordAsync(
                Principal(RacRoles.RiskReviewer), decision, CancellationToken.None));

            await using var verify = new RacDbContext(options);
            Assert.Empty(await verify.AuditEvents.ToArrayAsync());
            Assert.True((await verify.PaperAccounts.AsNoTracking().SingleAsync()).RiskLocked);
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Theory]
    [InlineData("testnet-enabled")]
    [InlineData("testnet-order")]
    [InlineData("invalid-position")]
    public async Task Unsafe_execution_or_position_evidence_rejects_recovery_review(string scenario)
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = Options();
        try
        {
            await using (var db = new RacDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.PaperAccounts.Add(new PaperAccount { Id = 1, Running = false,
                    RiskLocked = true, CashBrl = 79m });
                if (scenario == "testnet-enabled")
                    db.TestnetExecutionStates.Add(new TestnetExecutionState { Id = 1, Enabled = true });
                if (scenario == "testnet-order")
                    db.TestnetOrders.Add(new TestnetOrderRecord
                    {
                        PaperFillId = 1, Symbol = "BTCUSDT", Side = "BUY",
                        ClientOrderId = "isolated-review-test", CreatedUtc = DateTimeOffset.UtcNow
                    });
                if (scenario == "invalid-position")
                    db.PaperPositions.Add(new PaperPosition
                    {
                        Symbol = "BTCUSDT", Quantity = 0m, EntryPriceBrl = 1m,
                        StopPriceBrl = 1m, LastPriceBrl = 1m
                    });
                await db.SaveChangesAsync();
            }
            string version;
            await using (var db = new RacDbContext(options))
                version = Convert.ToBase64String(
                    (await db.PaperAccounts.AsNoTracking().SingleAsync()).RowVersion);
            var service = new PaperRecoveryDecisionService(new Factory(options), Authorization());
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RecordAsync(
                Principal(RacRoles.RiskReviewer),
                new("KEEP_LOCKED", "Manter bloqueio ate investigar evidencia inconsistente.", version),
                CancellationToken.None));

            await using var verify = new RacDbContext(options);
            var account = await verify.PaperAccounts.AsNoTracking().SingleAsync();
            Assert.True(account.RiskLocked);
            Assert.False(account.Running);
            Assert.Equal(79m, account.CashBrl);
            Assert.Equal(version, Convert.ToBase64String(account.RowVersion));
            Assert.Empty(await verify.AuditEvents.ToArrayAsync());
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task Identical_review_retry_is_idempotent_but_distinct_reviewers_are_preserved()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = Options();
        try
        {
            await using (var db = new RacDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.PaperAccounts.Add(new PaperAccount { Id = 1, Running = false,
                    RiskLocked = true, CashBrl = 79m });
                await db.SaveChangesAsync();
            }
            string version;
            await using (var db = new RacDbContext(options))
                version = Convert.ToBase64String(
                    (await db.PaperAccounts.AsNoTracking().SingleAsync()).RowVersion);
            var reviewer = Principal(RacRoles.RiskReviewer);
            var otherReviewer = Principal(RacRoles.RiskReviewer);
            var service = new PaperRecoveryDecisionService(new Factory(options), Authorization());
            var decision = new PaperRecoveryDecisionService.Decision("KEEP_LOCKED",
                "Preservar bloqueio para auditoria independente.", version);
            await service.RecordAsync(reviewer, decision, CancellationToken.None);
            await service.RecordAsync(reviewer, decision, CancellationToken.None);
            await service.RecordAsync(otherReviewer, decision, CancellationToken.None);

            await using var verify = new RacDbContext(options);
            var events = await verify.AuditEvents.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(2, events.Length);
            Assert.All(events, x => Assert.True(x.Description.Length <= 4000));
            var keys = events.Select(x => System.Text.Json.JsonDocument.Parse(x.Description))
                .ToArray();
            try
            {
                Assert.NotEqual(keys[0].RootElement.GetProperty("idempotencyKey").GetString(),
                    keys[1].RootElement.GetProperty("idempotencyKey").GetString());
            }
            finally { foreach (var key in keys) key.Dispose(); }
            var account = await verify.PaperAccounts.AsNoTracking().SingleAsync();
            Assert.True(account.RiskLocked);
            Assert.False(account.Running);
            Assert.Equal(version, Convert.ToBase64String(account.RowVersion));
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task Oversized_audit_evidence_is_rejected_without_writing_or_unlocking()
    {
        if (!OperatingSystem.IsWindows()) return;
        var options = Options();
        try
        {
            await using (var db = new RacDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.PaperAccounts.Add(new PaperAccount { Id = 1, Running = false,
                    RiskLocked = true, RiskReason = new string('R', 500) });
                for (var i = 0; i < 35; i++)
                    db.PaperPositions.Add(new PaperPosition
                    {
                        Symbol = $"ASSET{i:D2}USDT", Quantity = 1m,
                        EntryPriceBrl = 1m, StopPriceBrl = 1m, LastPriceBrl = 1m
                    });
                await db.SaveChangesAsync();
            }
            string version;
            await using (var db = new RacDbContext(options))
                version = Convert.ToBase64String(
                    (await db.PaperAccounts.AsNoTracking().SingleAsync()).RowVersion);
            var service = new PaperRecoveryDecisionService(new Factory(options), Authorization());
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RecordAsync(
                Principal(RacRoles.RiskReviewer),
                new("KEEP_LOCKED", "Analisar evidencias extensas antes de decidir.", version),
                CancellationToken.None));
            await using var verify = new RacDbContext(options);
            Assert.Empty(await verify.AuditEvents.ToArrayAsync());
            Assert.True((await verify.PaperAccounts.AsNoTracking().SingleAsync()).RiskLocked);
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static DbContextOptions<RacDbContext> Options() => new DbContextOptionsBuilder<RacDbContext>()
        .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_RECOVERY_DECISION_" +
            Guid.NewGuid().ToString("N") + ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True")
        .Options;

    private static IAuthorizationService Authorization()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRacAuthentication(development: true);
        return services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();
    }

    private static ClaimsPrincipal Principal(string role) => new(new ClaimsIdentity(new[]
    {
        new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString("D")),
        new Claim(ClaimTypes.Name, "reviewer-test"),
        new Claim(ClaimTypes.Role, role)
    }, "test"));
}