using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Api.Models;
using RAC.Domain;
using RAC.Infrastructure;
using RAC.CandidateBootstrap;

namespace RAC.CandidateBootstrap.Tests;

public sealed class CandidateBootstrapGuardTests
{
    private const string Run = "c84514ddf8aa4965ab733d2f8051ff1d";
    private const string Other = "d84514ddf8aa4965ab733d2f8051ff1d";
    private static string Secret => "RAC-Candidate!" + new string('a', 48);
    private static string OtherSecret => "RAC-Candidate!" + new string('b', 48);

    [Theory]
    [InlineData("")]
    [InlineData("00000000000000000000000000000000")]
    [InlineData("C84514DDF8AA4965AB733D2F8051FF1D")]
    [InlineData("c84514dd-f8aa-4965-ab73-3d2f8051ff1d")]
    [InlineData(" localhost ")]
    [InlineData("RAC_Isolated")]
    [InlineData("c84514ddf8aa4965ab733d2f8051ff1d;Server=localhost")]
    public void Scope_rejects_noncanonical_or_non_synthetic_identifiers(string run)
        => Assert.Throws<InvalidOperationException>(() => CandidateScope.Parse(run));

    [Fact]
    public void Scope_derives_only_the_disposable_endpoint_identity_and_tls()
    {
        var scope = CandidateScope.Parse(Run);
        var cs = new SqlConnectionStringBuilder(scope.MigrationConnectionString(Secret));
        Assert.Equal("tcp:rac-candidate-sql-" + Run + ",1433", cs.DataSource);
        Assert.Equal("RAC_Candidate_" + Run, cs.InitialCatalog);
        Assert.Equal("rac_bootstrap_" + Run, cs.UserID);
        Assert.Equal(SqlConnectionEncryptOption.Mandatory, cs.Encrypt);
        Assert.False(cs.TrustServerCertificate);
        Assert.False(cs.IntegratedSecurity);
        Assert.False(cs.PersistSecurityInfo);
        Assert.False(cs.Pooling);
        Assert.Equal(10, cs.ConnectTimeout);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sa")]
    [InlineData("some-existing-password")]
    [InlineData("RAC-Candidate!aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa;")]
    public void Secret_shape_fails_closed_without_echoing_the_secret(string secret)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            CandidateScope.Parse(Run).MigrationConnectionString(secret));
        if (secret.Length > 0) Assert.DoesNotContain(secret, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Fresh_database_requires_exact_id_marker_and_zero_user_objects()
    {
        var scope = CandidateScope.Parse(Run);
        scope.DemandFreshDatabase("RAC_Candidate_" + Run, Run, 0);
        Assert.Throws<InvalidOperationException>(() => scope.DemandFreshDatabase("RAC_Isolated", Run, 0));
        Assert.Throws<InvalidOperationException>(() => scope.DemandFreshDatabase("RAC_Candidate_" + Other, Run, 0));
        Assert.Throws<InvalidOperationException>(() => scope.DemandFreshDatabase("RAC_Candidate_" + Run, Other, 0));
        Assert.Throws<InvalidOperationException>(() => scope.DemandFreshDatabase("RAC_Candidate_" + Run, null, 0));
        Assert.Throws<InvalidOperationException>(() => scope.DemandFreshDatabase("RAC_Candidate_" + Run, Run, 1));
        Assert.Throws<InvalidOperationException>(() => scope.DemandFreshDatabase("RAC_Candidate_" + Run, Run, -1));
    }

    [Fact]
    public void Migration_inventory_is_the_exact_62_id_digest_before_any_connection()
    {
        var scope = CandidateScope.Parse(Run);
        using var db = new RacDbContext(new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(scope.MigrationConnectionString(Secret)).Options);
        var ids = db.Database.GetMigrations().ToArray(); // metadata only; no connection
        Assert.Equal(62, ids.Length);
        CandidateScope.DemandInventory(ids);
        Assert.Throws<InvalidOperationException>(() => CandidateScope.DemandInventory(ids[..61]));
        Assert.Throws<InvalidOperationException>(() => CandidateScope.DemandInventory(ids.Reverse().ToArray()));
        var tampered = ids.ToArray();
        tampered[61] += "_fake";
        Assert.Throws<InvalidOperationException>(() => CandidateScope.DemandInventory(tampered));
    }

    [Fact]
    public void Seed_identity_is_fictitious_and_locked_without_orders_or_authority_expansion()
    {
        var scope = CandidateScope.Parse(Run);
        var seed = scope.BuildSeed(Secret, OtherSecret);
        Assert.Equal("racown_" + Run, seed.Owner.UserName);
        Assert.Equal(seed.Owner.UserName.ToUpperInvariant(), seed.Owner.NormalizedUserName);
        Assert.Equal(RacRoles.Administrator, seed.Owner.Role);
        Assert.True(seed.Owner.Enabled);
        Assert.NotEqual(OtherSecret, seed.Owner.PasswordHash);
        var hasher = new PasswordHasher<RacUser>();
        Assert.Equal(PasswordVerificationResult.Success,
            hasher.VerifyHashedPassword(seed.Owner, seed.Owner.PasswordHash, OtherSecret));
        Assert.Equal(PasswordVerificationResult.Failed,
            hasher.VerifyHashedPassword(seed.Owner, seed.Owner.PasswordHash, Secret));
        Assert.Throws<InvalidOperationException>(() => scope.BuildSeed(Secret, Secret));
        var state = JsonSerializer.Deserialize<SimulationState>(seed.Checkpoint.StateJson)!;
        Assert.False(state.Running);
        Assert.True(state.RiskLocked);
        Assert.Empty(state.Positions);
        Assert.Empty(state.Trades);
        Assert.Empty(state.PendingEvents);
        Assert.Equal(seed.Checkpoint.Tick, state.Tick);
        Assert.True(seed.Lock.Active);
        Assert.False(seed.Paper.Running);
        Assert.True(seed.Paper.RiskLocked);
        Assert.Equal("AUTH_BOOTSTRAP_SYNTHETIC", seed.Audit.EventType);
        Assert.DoesNotContain(OtherSecret, seed.Audit.Description);
    }

    [Fact]
    public void Seed_target_counts_and_ownership_must_remain_empty()
    {
        var scope = CandidateScope.Parse(Run);
        scope.DemandEmptySeedTarget("RAC_Candidate_" + Run, Run, new long[9]);
        foreach (var i in Enumerable.Range(0,9))
        {
            var counts = new long[9];
            counts[i] = 1;
            Assert.Throws<InvalidOperationException>(() => scope.DemandEmptySeedTarget("RAC_Candidate_" + Run, Run, counts));
        }
        Assert.Throws<InvalidOperationException>(() => scope.DemandEmptySeedTarget("RAC_Candidate_" + Run, Other, new long[9]));
        Assert.Throws<InvalidOperationException>(() => scope.DemandEmptySeedTarget("RAC_Isolated", Run, new long[9]));
        Assert.Throws<InvalidOperationException>(() => scope.DemandEmptySeedTarget("RAC_Candidate_" + Run, Run, new long[8]));
    }
}