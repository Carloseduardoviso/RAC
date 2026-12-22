using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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
                const string attestationsPath = "/api/improvements/MEL-000001/transition-attestations";
                const string integrityPath = "/api/improvements/MEL-000001/evidence-integrity";
                using var anonymousIntegrity = await http.GetAsync(integrityPath, ct);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymousIntegrity.StatusCode);
                using var anonymousAttestations = await http.GetAsync(attestationsPath, ct);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymousAttestations.StatusCode);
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
                using var anonymousTransitionWrite = new HttpRequestMessage(HttpMethod.Post, transitionRequestsPath)
                {
                    Content = JsonContent.Create(transitionPayload)
                };
                using (var anonymousHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                    { BaseAddress = new Uri(app.Urls.Single()) })
                {
                    anonymousTransitionWrite.Headers.Add(RacAuthentication.CsrfHeader, "1");
                    using var anonymousWrite = await anonymousHttp.SendAsync(anonymousTransitionWrite, ct);
                    Assert.Equal(HttpStatusCode.Unauthorized, anonymousWrite.StatusCode);
                }
                using var invalidTransitionId = await http.PostAsJsonAsync(
                    "/api/improvements/INVALID/transition-requests", transitionPayload, ct);
                Assert.Equal(HttpStatusCode.BadRequest, invalidTransitionId.StatusCode);
                using var invalidTransitionQuery = await http.PostAsJsonAsync(
                    transitionRequestsPath + "?approved=true", transitionPayload, ct);
                Assert.Equal(HttpStatusCode.BadRequest, invalidTransitionQuery.StatusCode);
                using var wrongTransitionType = new HttpRequestMessage(HttpMethod.Post, transitionRequestsPath)
                {
                    Content = new StringContent("not-json", System.Text.Encoding.UTF8, "text/plain")
                };
                using var wrongTransitionTypeResponse = await http.SendAsync(wrongTransitionType, ct);
                Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongTransitionTypeResponse.StatusCode);
                using var tooLargeTransition = await http.PostAsJsonAsync(transitionRequestsPath,
                    new { transitionPayload.proposalDigest, transitionPayload.toStatus,
                        justification = new string('A', 17_000) }, ct);
                Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLargeTransition.StatusCode);
                using var shortTransition = await http.PostAsJsonAsync(transitionRequestsPath,
                    new { transitionPayload.proposalDigest, transitionPayload.toStatus, justification = "curta" }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, shortTransition.StatusCode);
                using var terminalTransition = await http.PostAsJsonAsync(transitionRequestsPath,
                    new { transitionPayload.proposalDigest, toStatus = "APOSENTADA",
                        transitionPayload.justification }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, terminalTransition.StatusCode);
                Assert.Empty(await db.ImprovementTransitionRequests.AsNoTracking().ToArrayAsync(ct));
                Assert.Equal("TRIAGEM", RacImprovementDashboard.Read(root).propostas.Single().status);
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

                var requestId = storedTransitions.Requests[0].Id;
                var preflightPath = "/api/improvements/MEL-000001/evidence-preflight?transitionRequestId=" + requestId;
                using var preflightResponse = await http.GetAsync(preflightPath, ct);
                Assert.Equal(HttpStatusCode.OK, preflightResponse.StatusCode);
                Assert.True(preflightResponse.Headers.CacheControl?.NoStore);
                var preflight = await preflightResponse.Content.ReadFromJsonAsync<RacImprovementEvidencePreflight.Result>(ct);
                Assert.NotNull(preflight);
                Assert.Equal("BLOCKED_ADVISORY_ONLY", preflight.State);
                Assert.False(preflight.StatusTransitionAuthorized);
                Assert.False(preflight.FinancialAuthorization);
                Assert.Contains(preflight.Findings, x => x.Code == "MISSING_OWNER_EVIDENCE");
                using var extraPreflight = await http.GetAsync(preflightPath + "&approve=true", ct);
                Assert.Equal(HttpStatusCode.BadRequest, extraPreflight.StatusCode);
                using var unknownPreflight = await http.GetAsync("/api/improvements/MEL-000001/evidence-preflight?transitionRequestId=" + Guid.NewGuid(), ct);
                Assert.Equal(HttpStatusCode.NotFound, unknownPreflight.StatusCode);
                var integrityBytes = Encoding.UTF8.GetBytes("Original synthetic audit source for isolated hash verification.");
                var integrityHash = Convert.ToHexString(SHA256.HashData(integrityBytes));
                var attestationPayload = new {
                    transitionRequestId = requestId, kind = "OWNER_EVIDENCE",
                    evidenceReference = "DOC-OWNER-0044",
                    evidenceSha256 = integrityHash,
                    justification = "Documento de origem declarado e ainda nao verificado."
                };
                using var emptyAttestations = await http.GetAsync(attestationsPath, ct);
                Assert.Equal(HttpStatusCode.OK, emptyAttestations.StatusCode);
                var emptyAttPage = await emptyAttestations.Content.ReadFromJsonAsync<RacImprovementDecisionStore.AttestationPage>(ct);
                Assert.NotNull(emptyAttPage);
                Assert.Empty(emptyAttPage.Attestations);
                Assert.False(emptyAttPage.OwnerAuthorizationVerified);
                Assert.False(emptyAttPage.IndependentEvidenceVerified);
                Assert.False(emptyAttPage.StatusTransitionAuthorized);
                Assert.False(emptyAttPage.FinancialAuthorization);
                http.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using var noAttestationCsrf = await http.PostAsJsonAsync(attestationsPath, attestationPayload, ct);
                Assert.Equal(HttpStatusCode.Forbidden, noAttestationCsrf.StatusCode);
                http.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using var invalidClaim = await http.PostAsJsonAsync(attestationsPath,
                    new { attestationPayload.transitionRequestId, attestationPayload.kind,
                        attestationPayload.evidenceReference, attestationPayload.evidenceSha256,
                        attestationPayload.justification, ownerAuthorizationVerified = true }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, invalidClaim.StatusCode);
                using var riskAsOwner = await http.PostAsJsonAsync(attestationsPath, attestationPayload, ct);
                Assert.Equal(HttpStatusCode.Forbidden, riskAsOwner.StatusCode);
                using var selfReview = await http.PostAsJsonAsync(attestationsPath,
                    new { attestationPayload.transitionRequestId, kind = "INDEPENDENT_EVIDENCE",
                        attestationPayload.evidenceReference, attestationPayload.evidenceSha256,
                        attestationPayload.justification }, ct);
                Assert.Equal(HttpStatusCode.Forbidden, selfReview.StatusCode);

                var owner = new RacUser {
                    UserName = "owner-declaration-test", NormalizedUserName = "OWNER-DECLARATION-TEST",
                    PasswordHash = "test-hash-no-login", Role = RacRoles.Administrator
                };
                var independent = new RacUser {
                    UserName = "independent-risk-test", NormalizedUserName = "INDEPENDENT-RISK-TEST",
                    PasswordHash = "test-hash-no-login", Role = RacRoles.RiskReviewer
                };
                var independentPassword = Guid.NewGuid().ToString("N") + "Aa!";
                independent.PasswordHash = new PasswordHasher<RacUser>().HashPassword(independent, independentPassword);
                db.Users.AddRange(owner, independent);
                await db.SaveChangesAsync(ct);
                ClaimsPrincipal AsPrincipal(RacUser actor) => new(new ClaimsIdentity(new [] {
                    new Claim(ClaimTypes.NameIdentifier, actor.Id.ToString("D")),
                    new Claim(ClaimTypes.Name, actor.UserName),
                    new Claim(ClaimTypes.Role, actor.Role) }, "test"));
                var ownerRecord = await store.RecordAttestationAsync(root, "MEL-000001", requestId,
                    "OWNER_EVIDENCE", attestationPayload.evidenceReference,
                    attestationPayload.evidenceSha256, attestationPayload.justification, AsPrincipal(owner), ct);
                Assert.Equal("DECLARED_UNVERIFIED", ownerRecord.VerificationStatus);
                var independentRecord = await store.RecordAttestationAsync(root, "MEL-000001", requestId,
                    "INDEPENDENT_EVIDENCE", "DOC-RISK-0044", new string('D', 64),
                    "Revisao documental independente sem autorizacao operacional.",
                    AsPrincipal(independent), ct);
                Assert.Equal("DECLARED_UNVERIFIED", independentRecord.VerificationStatus);
                await Assert.ThrowsAsync<InvalidOperationException>(() => store.RecordAttestationAsync(
                    root, "MEL-000001", requestId, "OWNER_EVIDENCE",
                    attestationPayload.evidenceReference, attestationPayload.evidenceSha256,
                    attestationPayload.justification, AsPrincipal(owner), ct));
                using var attestationHistory = await http.GetAsync(attestationsPath, ct);
                Assert.Equal(HttpStatusCode.OK, attestationHistory.StatusCode);
                var attestationPage = await attestationHistory.Content.ReadFromJsonAsync<RacImprovementDecisionStore.AttestationPage>(ct);
                Assert.NotNull(attestationPage);
                Assert.Equal(2, attestationPage.Attestations.Length);
                Assert.All(attestationPage.Attestations, x => Assert.Equal("DECLARED_UNVERIFIED", x.VerificationStatus));
                Assert.False(attestationPage.OwnerAuthorizationVerified);
                Assert.False(attestationPage.IndependentEvidenceVerified);
                Assert.False(attestationPage.StatusTransitionAuthorized);
                Assert.False(attestationPage.FinancialAuthorization);
                Assert.Equal("TRIAGEM", RacImprovementDashboard.Read(root).propostas.Single().status);

                using var emptyIntegrity = await http.GetAsync(integrityPath, ct);
                Assert.Equal(HttpStatusCode.OK, emptyIntegrity.StatusCode);
                var emptyIntegrityPage = await emptyIntegrity.Content.ReadFromJsonAsync<RacImprovementDecisionStore.IntegrityPage>(ct);
                Assert.NotNull(emptyIntegrityPage);
                Assert.Empty(emptyIntegrityPage.Checks);
                Assert.False(emptyIntegrityPage.OwnerAuthorizationVerified);
                Assert.False(emptyIntegrityPage.IndependentEvidenceVerified);
                Assert.False(emptyIntegrityPage.StatusTransitionAuthorized);
                Assert.False(emptyIntegrityPage.FinancialAuthorization);

                var integrityPayload = new { attestationId = ownerRecord.Id, fileBytes = integrityBytes };
                http.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using var integrityNoCsrf = await http.PostAsJsonAsync(integrityPath, integrityPayload, ct);
                Assert.Equal(HttpStatusCode.Forbidden, integrityNoCsrf.StatusCode);
                http.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using var integrityExtra = await http.PostAsJsonAsync(integrityPath,
                    new { integrityPayload.attestationId, integrityPayload.fileBytes,
                        ownerAuthorizationVerified = true }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, integrityExtra.StatusCode);
                using var integrityBadBytes = await http.PostAsJsonAsync(integrityPath,
                    new { integrityPayload.attestationId, fileBytes = "not base64!?" }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, integrityBadBytes.StatusCode);
                using var integritySelf = await http.PostAsJsonAsync(integrityPath, integrityPayload, ct);
                Assert.Equal(HttpStatusCode.Forbidden, integritySelf.StatusCode);
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    store.CheckEvidenceIntegrityAsync(root, "MEL-000001", ownerRecord.Id,
                        integrityBytes, AsPrincipal(owner), ct));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    store.CheckEvidenceIntegrityAsync(root, "MEL-000001", ownerRecord.Id,
                        integrityBytes, AsPrincipal(user), ct));
                await Assert.ThrowsAsync<RacImprovementDecisionStore.EvidenceDigestMismatchException>(() =>
                    store.CheckEvidenceIntegrityAsync(root, "MEL-000001", ownerRecord.Id,
                        Encoding.UTF8.GetBytes("different document"), AsPrincipal(independent), ct));
                Assert.Empty(await db.ImprovementEvidenceIntegrity.AsNoTracking().ToArrayAsync(ct));

                using var independentHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                    { BaseAddress = new Uri(app.Urls.Single()) };
                independentHttp.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using var independentLogin = await independentHttp.PostAsJsonAsync("/api/auth/login",
                    new { userName = independent.UserName, password = independentPassword }, ct);
                Assert.Equal(HttpStatusCode.OK, independentLogin.StatusCode);
                using var badHash = await independentHttp.PostAsJsonAsync(integrityPath,
                    new { integrityPayload.attestationId, fileBytes = Encoding.UTF8.GetBytes("wrong content") }, ct);
                Assert.Equal(HttpStatusCode.UnprocessableEntity, badHash.StatusCode);
                using var matchedHash = await independentHttp.PostAsJsonAsync(integrityPath, integrityPayload, ct);
                Assert.Equal(HttpStatusCode.OK, matchedHash.StatusCode);
                Assert.True(matchedHash.Headers.CacheControl?.NoStore);
                using var integrityResult = JsonDocument.Parse(await matchedHash.Content.ReadAsStringAsync(ct));
                Assert.Equal("HASH_MATCH_ONLY", integrityResult.RootElement.GetProperty("state").GetString());
                Assert.False(integrityResult.RootElement.GetProperty("ownerAuthorizationVerified").GetBoolean());
                Assert.False(integrityResult.RootElement.GetProperty("independentEvidenceVerified").GetBoolean());
                Assert.False(integrityResult.RootElement.GetProperty("statusTransitionAuthorized").GetBoolean());
                Assert.False(integrityResult.RootElement.GetProperty("financialAuthorization").GetBoolean());
                Assert.Equal(integrityHash, integrityResult.RootElement.GetProperty("receipt").GetProperty("calculatedSha256").GetString());
                using var repeatHash = await independentHttp.PostAsJsonAsync(integrityPath, integrityPayload, ct);
                Assert.Equal(HttpStatusCode.Conflict, repeatHash.StatusCode);
                using var integrityHistory = await http.GetAsync(integrityPath, ct);
                Assert.Equal(HttpStatusCode.OK, integrityHistory.StatusCode);
                var integrityPage = await integrityHistory.Content.ReadFromJsonAsync<RacImprovementDecisionStore.IntegrityPage>(ct);
                Assert.NotNull(integrityPage);
                Assert.Single(integrityPage.Checks);
                Assert.Equal("HASH_MATCH_ONLY", integrityPage.Checks[0].Result);
                Assert.Equal(integrityBytes.Length, integrityPage.Checks[0].ByteCount);
                Assert.False(integrityPage.OwnerAuthorizationVerified);
                Assert.False(integrityPage.IndependentEvidenceVerified);
                Assert.False(integrityPage.StatusTransitionAuthorized);
                Assert.False(integrityPage.FinancialAuthorization);
                Assert.Equal("TRIAGEM", RacImprovementDashboard.Read(root).propostas.Single().status);

                var declarationPayload = new
                {
                    transitionRequestId = storedTransitions.Requests[0].Id,
                    kind = "INDEPENDENT_EVIDENCE",
                    evidenceReference = "PROTOCOL-TEST-001",
                    evidenceSha256 = new string('A', 64),
                    justification = "Declaracao sintetica para teste sem verificacao independente."
                };
                using var anonymousAttestationPost = new HttpRequestMessage(HttpMethod.Post, attestationsPath)
                {
                    Content = JsonContent.Create(declarationPayload)
                };
                anonymousAttestationPost.Headers.Add(RacAuthentication.CsrfHeader, "1");
                using (var anonymousHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                    { BaseAddress = new Uri(app.Urls.Single()) })
                using (var anonymousResult = await anonymousHttp.SendAsync(anonymousAttestationPost, ct))
                    Assert.Equal(HttpStatusCode.Unauthorized, anonymousResult.StatusCode);
                http.DefaultRequestHeaders.Remove(RacAuthentication.CsrfHeader);
                using var attestationNoCsrf = await http.PostAsJsonAsync(attestationsPath, declarationPayload, ct);
                Assert.Equal(HttpStatusCode.Forbidden, attestationNoCsrf.StatusCode);
                http.DefaultRequestHeaders.Add(RacAuthentication.CsrfHeader, "1");
                using var malformedAttestation = await http.PostAsJsonAsync(attestationsPath,
                    new { declarationPayload.transitionRequestId, declarationPayload.kind,
                        declarationPayload.evidenceReference, declarationPayload.evidenceSha256,
                        declarationPayload.justification, statusTransitionAuthorized = true }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, malformedAttestation.StatusCode);
                using var wrongEvidence = await http.PostAsJsonAsync(attestationsPath,
                    new { declarationPayload.transitionRequestId, declarationPayload.kind,
                        declarationPayload.evidenceReference, evidenceSha256 = "broken",
                        declarationPayload.justification }, ct);
                Assert.Equal(HttpStatusCode.BadRequest, wrongEvidence.StatusCode);
                using var duplicateSelfReview = await http.PostAsJsonAsync(attestationsPath, declarationPayload, ct);
                Assert.Equal(HttpStatusCode.Forbidden, duplicateSelfReview.StatusCode);
                using var ownerWrongRole = await http.PostAsJsonAsync(attestationsPath,
                    new { declarationPayload.transitionRequestId, kind = "OWNER_EVIDENCE",
                        declarationPayload.evidenceReference, declarationPayload.evidenceSha256,
                        declarationPayload.justification }, ct);
                Assert.Equal(HttpStatusCode.Forbidden, ownerWrongRole.StatusCode);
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
                // The API authorization fallback denies unclassified method-routing endpoints.
                Assert.Equal(HttpStatusCode.Forbidden, prohibitedTransition.StatusCode);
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
                using var operatorAttestations = await http.GetAsync(attestationsPath, ct);
                Assert.Equal(HttpStatusCode.Forbidden, operatorAttestations.StatusCode);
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
            var recordedAttestation = await db.ImprovementTransitionAttestations.AsNoTracking()
                .SingleAsync(x => x.Kind == "OWNER_EVIDENCE", ct);
            var attestationUpdate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE rac.ImprovementTransitionAttestations SET VerificationStatus = 'VERIFIED' WHERE Id = {recordedAttestation.Id}", ct));
            Assert.Equal(51008, attestationUpdate.Number);
            var attestationDelete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM rac.ImprovementTransitionAttestations WHERE Id = {recordedAttestation.Id}", ct));
            Assert.Equal(51008, attestationDelete.Number);
            Assert.Equal(2, await db.ImprovementTransitionAttestations.AsNoTracking().CountAsync(ct));
            Assert.False(await db.ImprovementTransitionAttestations.AsNoTracking()
                .AnyAsync(x => x.VerificationStatus != "DECLARED_UNVERIFIED", ct));
            var integrityRecord = await db.ImprovementEvidenceIntegrity.AsNoTracking().SingleAsync(ct);
            Assert.Equal("HASH_MATCH_ONLY", integrityRecord.Result);
            Assert.Equal(integrityRecord.DeclaredSha256, integrityRecord.CalculatedSha256);
            var integrityUpdate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE rac.ImprovementEvidenceIntegrity SET Result = 'OWNER_VERIFIED' WHERE Id = {integrityRecord.Id}", ct));
            Assert.Equal(51009, integrityUpdate.Number);
            var integrityDelete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM rac.ImprovementEvidenceIntegrity WHERE Id = {integrityRecord.Id}", ct));
            Assert.Equal(51009, integrityDelete.Number);
            Assert.Equal("HASH_MATCH_ONLY", (await db.ImprovementEvidenceIntegrity.AsNoTracking().SingleAsync(ct)).Result);
            Assert.Equal("TRIAGEM", RacImprovementDashboard.Read(root).propostas.Single().status);
        }
        finally
        {
            try { await db.Database.EnsureDeletedAsync(); }
            finally { Directory.Delete(root, true); }
        }
    }
}
