using System.Security.Claims;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Api;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacImprovementSqlAuditTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task Localdb_records_human_opinion_and_rejects_sql_mutations()
    {
        if (!OperatingSystem.IsWindows()) return; // LocalDB integration is Windows-only.
        var connection = @"Server=(localdb)\MSSQLLocalDB;Database=RAC_IMPROVEMENT_AUDIT_" +
            Guid.NewGuid().ToString("N") + ";Integrated Security=True;TrustServerCertificate=True;Connect Timeout=10";
        var options = new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection).Options;
        await using var db = new RacDbContext(options);
        var root = Path.Combine(Path.GetTempPath(), "rac-improvement-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        void Write(string file, string json) => File.WriteAllText(Path.Combine(root, "docs", file), json);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        try
        {
            Write("RAC-MELHORIAS-REGISTRO.json", """[{"id":"MEL-000001","titulo":"Proposta teste","status":"TRIAGEM","requisito":"44.09"}]""");
            Write("RAC-MELHORIAS-TRIAGEM.json", """{"schemaVersion":2,"modo":"SOMENTE_LEITURA","resultados":[{"id":"MEL-000001"}]}""");
            Write("RAC-MELHORIAS-AVALIACAO.json", """{"schemaVersion":1,"modo":"SOMENTE_LEITURA","avaliacoes":[{"id":"MEL-000001","statusProposta":"TRIAGEM"}]}""");
            Write("RAC-MELHORIAS-PRIORIZACAO.json", """{"schemaVersion":1,"modo":"SOMENTE_LEITURA","propostas":[{"id":"MEL-000001","titulo":"Proposta teste","statusProposta":"TRIAGEM","pendencias":[]}]}""");
            Write("RAC-MELHORIAS-EXPERIMENTOS.json", """{"schemaVersion":1,"modo":"SOMENTE_LEITURA","itens":[]}""");
            Write("RAC-MELHORIAS-REVISAO-DESEMPENHO.json", """{"schemaVersion":1,"modo":"SOMENTE_LEITURA","itens":[]}""");
            await db.Database.MigrateAsync(ct);
            var user = new RacUser { UserName = "audit-test", NormalizedUserName = "AUDIT-TEST",
                PasswordHash = "not-a-real-password-hash", Role = RacRoles.RiskReviewer };
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
            var principal = new ClaimsPrincipal(new ClaimsIdentity(new[] {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(ClaimTypes.Role, user.Role) }, "test"));
            var store = new RacImprovementDecisionStore(new Factory(options));
            var digest = RacImprovementDecisionStore.Fingerprint(RacImprovementDashboard.Read(root).propostas.Single());
            const string reason = "Justificativa sintetica para teste.";
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.RecordAsync(
                root, "MEL-000001", "wrong-digest", "APROVAR", reason, principal, ct));
            var recorded = await store.RecordAsync(root, "MEL-000001", digest, "APROVAR", reason, principal, ct);
            Assert.Equal(user.Id, recorded.ReviewerId);
            Assert.Equal(digest, recorded.ProposalDigest);
            Assert.Equal("APROVAR", recorded.Decision);
            Assert.Equal("TRIAGEM", RacImprovementDashboard.Read(root).propostas.Single().status);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.RecordAsync(
                root, "MEL-000001", digest, "REJEITAR", reason, principal, ct));
            var update = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE rac.ImprovementDecisions SET Decision = 'REJEITAR' WHERE Id = {recorded.Id}", ct));
            Assert.Equal(51006, update.Number);
            var delete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM rac.ImprovementDecisions WHERE Id = {recorded.Id}", ct));
            Assert.Equal(51006, delete.Number);
            Assert.Equal("APROVAR", (await db.ImprovementDecisions.AsNoTracking().SingleAsync(ct)).Decision);
        }
        finally
        {
            try { await db.Database.EnsureDeletedAsync(); }
            finally { Directory.Delete(root, true); }
        }
    }
}
