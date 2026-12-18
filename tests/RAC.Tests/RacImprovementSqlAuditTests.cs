using System.Security.Claims;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using RAC.Api.Security;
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
            var password = Guid.NewGuid().ToString("N") + "Aa!";
            user.PasswordHash = new PasswordHasher<RacUser>().HashPassword(user, password);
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
            // Exercise the production cookie login and authorization pipeline against the disposable database.
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton<IDbContextFactory<RacDbContext>>(new Factory(options));
            builder.Services.AddRacAuthentication(true);
            builder.Services.AddScoped<RacImprovementDecisionStore>();
            await using var app = builder.Build();
            app.UseRacSecurity();
            app.MapRacAuthentication();
            app.MapRacImprovementDecisions(root);
            await app.StartAsync(ct);
            try
            {
                using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                    { BaseAddress = new Uri(app.Urls.Single()) };
                const string reviewPath = "/api/improvements/MEL-000001/review";
                const string decisionsPath = "/api/improvements/MEL-000001/decisions";
                const string readinessPath = "/api/improvements/MEL-000001/transition-readiness";
                const string transitionRequestsPath = "/api/improvements/MEL-000001/transition-requests";
                using var anonymousTransitionRequests = await http.GetAsync(transitionRequestsPath, ct);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymousTransitionRequests.StatusCode);
                using var anonymousReadiness = await http.GetAsync(readinessPath, ct);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymousReadiness.StatusCode);
                using var anonymous = await http.GetAsync(reviewPath, ct);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
                http.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using var login = await http.PostAsJsonAsync("/api/auth/login",
                    new { userName = user.UserName, password }, ct);
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                using var reviewResponse = await http.GetAsync(reviewPath, ct);
                Assert.Equal(HttpStatusCode.OK, reviewResponse.StatusCode);
                Assert.True(reviewResponse.Headers.CacheControl?.NoStore);
                var reviewPacket = await reviewResponse.Content.ReadFromJsonAsync<RacImprovementDecisionStore.ReviewPacket>(ct);
                Assert.NotNull(reviewPacket);
                Assert.True(reviewPacket.CanSubmitOpinion);
                Assert.False(reviewPacket.StatusTransitionAuthorized);
                Assert.False(reviewPacket.FinancialAuthorization);
                Assert.Equal(digest, reviewPacket.ProposalDigest);
                using var firstReadiness = await http.GetAsync(readinessPath, ct);
                Assert.Equal(HttpStatusCode.OK, firstReadiness.StatusCode);
                Assert.True(firstReadiness.Headers.CacheControl?.NoStore);
                var firstGates = await firstReadiness.Content.ReadFromJsonAsync<RacImprovementTransitionPolicy.ReadinessPacket>(ct);
                Assert.NotNull(firstGates);
                Assert.Equal("TRIAGEM", firstGates.DocumentaryStatus);
                Assert.Contains("PARECER_RISCO_INDEPENDENTE_AUSENTE", firstGates.GateCodes);
                Assert.False(firstGates.StatusTransitionAuthorized);
                Assert.False(firstGates.FinancialAuthorization);
                Assert.Equal(digest, firstGates.ProposalDigest);

                var transitionPayload = new
                {
                    proposalDigest = digest, toStatus = "APROVADA",
                    justification = "Solicitacao sintetica para avaliacao futura independente."
                };
                using var transitionEmpty = await http.GetAsync(transitionRequestsPath, ct);
                Assert.Equal(HttpStatusCode.OK, transitionEmpty.StatusCode);
                var emptyTransitions = await transitionEmpty.Content.ReadFromJsonAsync<RacImprovementDecisionStore.TransitionRequestsPage>(ct);
                Assert.NotNull(emptyTransitions);
                Assert.Empty(emptyTransitions.Requests);
                Assert.False(emptyTransitions.StatusTransitionAuthorized);
                Assert.False(emptyTransitions.FinancialAuthorization);
                using var missingTransitionCsrf = new HttpRequestMessage(HttpMethod.Post, transitionRequestsPath)
                {
                    Content = JsonContent.Create(transitionPayload)
                };
                http.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using var transitionCsrfResponse = await http.SendAsync(missingTransitionCsrf, ct);
                Assert.Equal(HttpStatusCode.Forbidden, transitionCsrfResponse.StatusCode);
                http.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using var badTransition = await http.PostAsJsonAsync(transitionRequestsPath,
                    new { proposalDigest = digest, toStatus = "HOMOLOGADA", transitionPayload.justification }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, badTransition.StatusCode);
                using var staleTransition = await http.PostAsJsonAsync(transitionRequestsPath,
                    new { proposalDigest = new string('B', 64), transitionPayload.toStatus, transitionPayload.justification }, ct);
                Assert.Equal(HttpStatusCode.Conflict, staleTransition.StatusCode);
                using var extraTransition = await http.PostAsJsonAsync(transitionRequestsPath,
                    new { transitionPayload.proposalDigest, transitionPayload.toStatus, transitionPayload.justification, financialAuthorization = true }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, extraTransition.StatusCode);
                using var transitionResponse = await http.PostAsJsonAsync(transitionRequestsPath, transitionPayload, ct);
                Assert.Equal(HttpStatusCode.OK, transitionResponse.StatusCode);
                Assert.True(transitionResponse.Headers.CacheControl?.NoStore);
                using var transitionJson = JsonDocument.Parse(await transitionResponse.Content.ReadAsStringAsync(ct));
                Assert.Equal("SOLICITACAO_REGISTRADA_PENDENTE", transitionJson.RootElement.GetProperty("state").GetString());
                Assert.False(transitionJson.RootElement.GetProperty("statusTransitionAuthorized").GetBoolean());
                Assert.False(transitionJson.RootElement.GetProperty("financialAuthorization").GetBoolean());
                using var repeatedTransition = await http.PostAsJsonAsync(transitionRequestsPath, transitionPayload, ct);
                Assert.Equal(HttpStatusCode.Conflict, repeatedTransition.StatusCode);
                using var transitionHistory = await http.GetAsync(transitionRequestsPath, ct);
                Assert.Equal(HttpStatusCode.OK, transitionHistory.StatusCode);
                var storedTransitions = await transitionHistory.Content.ReadFromJsonAsync<RacImprovementDecisionStore.TransitionRequestsPage>(ct);
                Assert.NotNull(storedTransitions);
                Assert.Single(storedTransitions.Requests);
                Assert.Equal(user.Id, storedTransitions.Requests[0].RequesterId);
                Assert.Equal("TRIAGEM", storedTransitions.Requests[0].FromStatus);
                Assert.Equal("APROVADA", storedTransitions.Requests[0].ToStatus);
                Assert.False(storedTransitions.StatusTransitionAuthorized);
                Assert.False(storedTransitions.FinancialAuthorization);
                Assert.Equal("TRIAGEM", RacImprovementDashboard.Read(root).propostas.Single().status);

                var payload = new { proposalDigest = digest, decision = "APROVAR", justification = reason };
                http.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using var noCsrf = await http.PostAsJsonAsync(decisionsPath, payload, ct);
                Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);
                http.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using var stale = await http.PostAsJsonAsync(decisionsPath,
                    new { proposalDigest = new string('A', 64), decision = "APROVAR", justification = reason }, ct);
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                using var extra = await http.PostAsJsonAsync(decisionsPath,
                    new { proposalDigest = digest, decision = "APROVAR", justification = reason, financialAuthorization = true }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
                using var invalid = await http.PostAsJsonAsync(decisionsPath,
                    new { proposalDigest = digest, decision = "EXECUTAR", justification = reason }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                Assert.Empty(await db.ImprovementDecisions.AsNoTracking().ToArrayAsync(ct));
                using var accepted = await http.PostAsJsonAsync(decisionsPath, payload, ct);
                Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
                Assert.True(accepted.Headers.CacheControl?.NoStore);
                using var resultJson = JsonDocument.Parse(await accepted.Content.ReadAsStringAsync(ct));
                Assert.False(resultJson.RootElement.GetProperty("statusTransitionAuthorized").GetBoolean());
                Assert.False(resultJson.RootElement.GetProperty("financialAuthorization").GetBoolean());
                using var repeated = await http.PostAsJsonAsync(decisionsPath, payload, ct);
                Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
                using var after = await http.GetAsync(reviewPath, ct);
                var updated = await after.Content.ReadFromJsonAsync<RacImprovementDecisionStore.ReviewPacket>(ct);
                Assert.NotNull(updated);
                Assert.False(updated.CanSubmitOpinion);
                using var history = await http.GetAsync(decisionsPath, ct);
                Assert.Equal(HttpStatusCode.OK, history.StatusCode);
                var historyPage = await history.Content.ReadFromJsonAsync<RacImprovementDecisionStore.HistoryPage>(ct);
                Assert.NotNull(historyPage);
                Assert.Single(historyPage.Decisions);
                Assert.Equal(user.Id, historyPage.Decisions[0].ReviewerId);
                Assert.False(historyPage.FinancialAuthorization);
                Assert.False(historyPage.StatusTransitionAuthorized);
                Assert.False(historyPage.Truncated);
                using var afterReadiness = await http.GetAsync(readinessPath, ct);
                Assert.Equal(HttpStatusCode.OK, afterReadiness.StatusCode);
                var afterGates = await afterReadiness.Content.ReadFromJsonAsync<RacImprovementTransitionPolicy.ReadinessPacket>(ct);
                Assert.NotNull(afterGates);
                Assert.Equal(1, afterGates.ApprovingRiskReviewers);
                Assert.Contains("PARECER_ADMINISTRADOR_AUSENTE", afterGates.GateCodes);
                Assert.False(afterGates.StatusTransitionAuthorized);
                Assert.False(afterGates.FinancialAuthorization);
                using var prohibitedTransition = await http.PostAsJsonAsync(readinessPath,
                    new { toStatus = "APROVADA" }, ct);
                Assert.Equal(HttpStatusCode.MethodNotAllowed, prohibitedTransition.StatusCode);
                using var badId = await http.GetAsync("/api/improvements/INVALID/review", ct);
                Assert.Equal(HttpStatusCode.BadRequest, badId.StatusCode);

                // Revoking the human account invalidates even an existing cookie.
                user.Enabled = false;
                await db.SaveChangesAsync(ct);
                using var disabled = await http.GetAsync(reviewPath, ct);
                Assert.Equal(HttpStatusCode.Unauthorized, disabled.StatusCode);
                user.Enabled = true;
                user.Role = RacRoles.Operator;
                await db.SaveChangesAsync(ct);
                using var operatorLogin = await http.PostAsJsonAsync("/api/auth/login",
                    new { userName = user.UserName, password }, ct);
                Assert.Equal(HttpStatusCode.OK, operatorLogin.StatusCode);
                using var operatorRead = await http.GetAsync(reviewPath, ct);
                Assert.Equal(HttpStatusCode.Forbidden, operatorRead.StatusCode);
                using var operatorHistory = await http.GetAsync(decisionsPath, ct);
                Assert.Equal(HttpStatusCode.Forbidden, operatorHistory.StatusCode);
                using var operatorReadiness = await http.GetAsync(readinessPath, ct);
                Assert.Equal(HttpStatusCode.Forbidden, operatorReadiness.StatusCode);
                using var operatorTransitionRequests = await http.GetAsync(transitionRequestsPath, ct);
                Assert.Equal(HttpStatusCode.Forbidden, operatorTransitionRequests.StatusCode);
                using var operatorTransitionPost = await http.PostAsJsonAsync(transitionRequestsPath, transitionPayload, ct);
                Assert.Equal(HttpStatusCode.Forbidden, operatorTransitionPost.StatusCode);
                using var operatorPost = await http.PostAsJsonAsync(decisionsPath, payload, ct);
                Assert.Equal(HttpStatusCode.Forbidden, operatorPost.StatusCode);
                user.Role = RacRoles.RiskReviewer;
                await db.SaveChangesAsync(ct);
            }
            finally { await app.StopAsync(); }
            var recorded = await db.ImprovementDecisions.AsNoTracking().SingleAsync(ct);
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
            var transition = await db.ImprovementTransitionRequests.AsNoTracking().SingleAsync(ct);
            Assert.Equal("APROVADA", transition.ToStatus);
            Assert.Equal("TRIAGEM", transition.FromStatus);
            var transitionUpdate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE rac.ImprovementTransitionRequests SET ToStatus = 'REJEITADA' WHERE Id = {transition.Id}", ct));
            Assert.Equal(51007, transitionUpdate.Number);
            var transitionDelete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM rac.ImprovementTransitionRequests WHERE Id = {transition.Id}", ct));
            Assert.Equal(51007, transitionDelete.Number);
            Assert.Equal("APROVADA", (await db.ImprovementTransitionRequests.AsNoTracking().SingleAsync(ct)).ToStatus);
            Assert.Equal("TRIAGEM", RacImprovementDashboard.Read(root).propostas.Single().status);
        }
        finally
        {
            try { await db.Database.EnsureDeletedAsync(); }
            finally { Directory.Delete(root, true); }
        }
    }
}
