using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacAgentCredentialSqlTests
{
    private sealed class TestFactory(DbContextOptions<RacDbContext> options) : IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext() => new(options);
        public Task<RacDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new RacDbContext(options));
    }
    [Fact]
    public async Task Credentials_are_hashed_rotatable_revocable_and_require_active_agent()
    {
        if (!OperatingSystem.IsWindows()) return;

        var options = new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_AGENT_AUTH_" +
                Guid.NewGuid().ToString("N") +
                ";Integrated Security=True;TrustServerCertificate=True")
            .Options;

        try
        {
            await using (var setup = new RacDbContext(options))
            {
                await setup.Database.MigrateAsync();
                setup.OrganizationMembers.Add(new RacOrganizationMember
                {
                    Id = "test-agent-auth", Name = "Test Agent", Role = "TEST_ROLE",
                    State = "ACTIVE", CreatedUtc = DateTimeOffset.UtcNow
                });
                await setup.SaveChangesAsync();
            }

            var store = new RacAgentCredentialStore(new TestFactory(options));
            var first = await store.IssueAsync("test-agent-auth", 30, CancellationToken.None);
            Assert.StartsWith("racag1.", first.Token);
            Assert.Equal("test-agent-auth", first.AgentId);

            var valid = await store.AuthenticateAsync(first.Token, CancellationToken.None);
            Assert.NotNull(valid);
            Assert.Equal("test-agent-auth", valid.Id);
            Assert.Equal("Test Agent", valid.Name);

            var secretStart = first.Token.LastIndexOf('.') + 1;
            var wrong = first.Token[..secretStart] + (first.Token[secretStart] == 'A' ? "B" : "A") + first.Token[(secretStart + 1)..];
            Assert.Null(await store.AuthenticateAsync(wrong, CancellationToken.None));
            Assert.Null(await store.AuthenticateAsync("racag1.invalid.not-a-secret", CancellationToken.None));
            Assert.Null(await store.AuthenticateAsync(first.Token + "=", CancellationToken.None));
            Assert.Null(await store.AuthenticateAsync(first.Token.Insert(secretStart + 1, " "), CancellationToken.None));
            // For 32 bytes the last base64url character has two unused bits; alternate encodings must fail.
            const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
            var index = alphabet.IndexOf(first.Token[^1]);
            Assert.Equal(0, index % 4);
            var nonCanonical = first.Token[..^1] + alphabet[index + 1];
            Assert.Null(await store.AuthenticateAsync(nonCanonical, CancellationToken.None));

            await using (var inspect = new RacDbContext(options))
            {
                var stored = await inspect.AgentCredentials.SingleAsync();
                Assert.Equal(32, stored.SecretHash.Length);
                Assert.NotEqual(first.Token, Convert.ToBase64String(stored.SecretHash));
            }

            var second = await store.IssueAsync("test-agent-auth", 7, CancellationToken.None);
            Assert.NotEqual(first.Id, second.Id);
            Assert.Null(await store.AuthenticateAsync(first.Token, CancellationToken.None));
            Assert.NotNull(await store.AuthenticateAsync(second.Token, CancellationToken.None));

            await using (var pause = new RacDbContext(options))
            {
                var member = await pause.OrganizationMembers.SingleAsync(x => x.Id == "test-agent-auth");
                member.State = "PAUSED";
                await pause.SaveChangesAsync();
            }
            Assert.Null(await store.AuthenticateAsync(second.Token, CancellationToken.None));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                store.IssueAsync("test-agent-auth", 30, CancellationToken.None));

            await using (var resume = new RacDbContext(options))
            {
                var member = await resume.OrganizationMembers.SingleAsync(x => x.Id == "test-agent-auth");
                member.State = "ACTIVE";
                await resume.SaveChangesAsync();
            }
            Assert.NotNull(await store.AuthenticateAsync(second.Token, CancellationToken.None));

            await using (var expire = new RacDbContext(options))
            {
                var credential = await expire.AgentCredentials.SingleAsync(x => x.Id == second.Id);
                credential.ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
                await expire.SaveChangesAsync();
            }
            Assert.Null(await store.AuthenticateAsync(second.Token, CancellationToken.None));
            Assert.True(await store.RevokeAsync("test-agent-auth", second.Id, CancellationToken.None));
            Assert.False(await store.RevokeAsync("test-agent-auth", second.Id, CancellationToken.None));
            Assert.Null(await store.AuthenticateAsync(second.Token, CancellationToken.None));
        }
        finally
        {
            await using var cleanup = new RacDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public void Agent_credential_model_has_one_unrevoked_credential_per_agent()
    {
        using var db = new RacDbContext(new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer("Server=(local);Database=AgentCredentialModelInspection;Integrated Security=True;TrustServerCertificate=True")
            .Options);
        var entity = db.Model.FindEntityType(typeof(RacAgentCredential));
        Assert.NotNull(entity);
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique && index.Properties.Single().Name == nameof(RacAgentCredential.AgentId) &&
            index.GetFilter() == "[RevokedUtc] IS NULL");
        Assert.Equal("binary(32)", entity.FindProperty(nameof(RacAgentCredential.SecretHash))!.GetColumnType());
    }
}
