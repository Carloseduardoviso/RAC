using Microsoft.Data.SqlClient;
using RAC.Api.Security;
using static RAC.Api.Security.RacAgentDelegationPreflight;
using static RAC.Api.Security.RacIsolatedDelegationRehearsal;

namespace RAC.Tests;

public sealed class RacIsolatedDelegationSqlJournalTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private static TaskProof Proof()
    {
        var ana = new Agent("ana", "COORDINATION");
        var rebeca = new Agent("rebeca", "RESEARCH");
        var carlos = new Agent("carlos", "RISK");
        RoleProof Role(Agent agent) => new(agent.Id, agent.Role, Guid.NewGuid(), Now.AddMinutes(15));
        return new(new(Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"),
            ana, rebeca, carlos, RacAgentCompetencies.CollectiveReview, Now.AddMinutes(10)),
            new string('a',64), Role(ana), Role(rebeca), Role(carlos),
            Role(new(Guid.NewGuid().ToString("D"), "OWNER")));
    }

    private static Command Event(TaskProof p, string action, long version) =>
        new(Guid.NewGuid(), version, action, action switch
        {
            "PROPOSE" => p.Requester, "TECHNICAL_APPROVE" => p.TechnicalReviewer,
            "RISK_APPROVE" or "RISK_VETO" => p.RiskReviewer, _ => p.Owner
        }, p);

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly Guid id = Guid.NewGuid();
        private string Name => "RAC_DELEGATION_REHEARSAL_" + id.ToString("N");
        private bool created;
        private DirectoryInfo? restoredDirectory;
        public RacIsolatedDelegationSqlJournal Store() => new(id);
        private SqlConnection Connection(bool master = false) => new(new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\MSSQLLocalDB", InitialCatalog = master ? "master" : Name,
            IntegratedSecurity = true, TrustServerCertificate = true, Pooling = false, ConnectTimeout = 10
        }.ConnectionString);

        public static async Task<Fixture> Create()
        {
            var f = new Fixture();
            try
            {
                await using (var master = f.Connection(true))
                {
                    await master.OpenAsync();
                    await using var create = new SqlCommand($"CREATE DATABASE [{f.Name}]", master);
                    await create.ExecuteNonQueryAsync();
                    f.created = true;
                }
                await f.Sql("""
                    CREATE TABLE dbo.DelegationRehearsalHead (
                      Id int NOT NULL PRIMARY KEY CHECK (Id=1),
                      Version int NOT NULL CHECK (Version BETWEEN 0 AND 5),
                      HeadDigest char(64) NOT NULL,
                      ObservedUtc datetimeoffset(7) NULL);
                    INSERT dbo.DelegationRehearsalHead VALUES(1,0,REPLICATE('0',64),NULL);
                    CREATE TABLE dbo.DelegationRehearsalJournal (
                      Version int NOT NULL PRIMARY KEY CHECK (Version BETWEEN 1 AND 5),
                      EventId uniqueidentifier NOT NULL UNIQUE,
                      Payload nvarchar(4000) NOT NULL,
                      Digest char(64) NOT NULL);
                    CREATE TABLE dbo.DelegationRehearsalCredential (
                      Id uniqueidentifier NOT NULL PRIMARY KEY,
                      AgentId nvarchar(80) NOT NULL,
                      [Role] nvarchar(80) NOT NULL,
                      ExpiresUtc datetimeoffset(7) NOT NULL,
                      RevokedUtc datetimeoffset(7) NULL);
                    CREATE TABLE dbo.DelegationRehearsalReview (
                      Id int NOT NULL PRIMARY KEY CHECK(Id=1),
                      RunId uniqueidentifier NOT NULL UNIQUE,
                      CredentialId uniqueidentifier NOT NULL,
                      TaskId uniqueidentifier NOT NULL,
                      ScopeId uniqueidentifier NOT NULL,
                      ArtifactDigest char(64) NOT NULL,
                      ArtifactBytes int NOT NULL CHECK(ArtifactBytes BETWEEN 1 AND 4096),
                      DelegationVersion bigint NOT NULL CHECK(DelegationVersion=4),
                      ReviewedUtc datetimeoffset(7) NOT NULL);
                    """);
                return f;
            }
            catch { await f.DisposeAsync(); throw; }
        }

        public async Task Sql(string sql)
        {
            await using var conn = Connection();
            await conn.OpenAsync();
            await using var cmd = new SqlCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<int> Count()
        {
            await using var conn = Connection();
            await conn.OpenAsync();
            await using var cmd = new SqlCommand("SELECT COUNT(*) FROM dbo.DelegationRehearsalJournal", conn);
            return (int)(await cmd.ExecuteScalarAsync())!;
        }


        public async Task SeedCredentials(TaskProof proof)
        {
            await using var conn = Connection();
            await conn.OpenAsync();
            foreach (var role in new[] { proof.Requester, proof.TechnicalReviewer, proof.RiskReviewer, proof.Owner })
            {
                await using var cmd = new SqlCommand(
                    "INSERT dbo.DelegationRehearsalCredential(Id,AgentId,[Role],ExpiresUtc) VALUES(@id,@agent,@role,@expiry)", conn);
                cmd.Parameters.AddWithValue("@id", role.CredentialId);
                cmd.Parameters.AddWithValue("@agent", role.Id);
                cmd.Parameters.AddWithValue("@role", role.Role);
                cmd.Parameters.AddWithValue("@expiry", role.LeaseExpiresAt);
                await cmd.ExecuteNonQueryAsync();
            }
        }

        public async Task RevokeCredential(Guid id)
        {
            await using var conn = Connection();
            await conn.OpenAsync();
            await using var cmd = new SqlCommand(
                "UPDATE dbo.DelegationRehearsalCredential SET RevokedUtc=@utc WHERE Id=@id", conn);
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@utc", Now);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        public async Task<int> ReviewCount()
        {
            await using var conn = Connection();
            await conn.OpenAsync();
            await using var cmd = new SqlCommand("SELECT COUNT(*) FROM dbo.DelegationRehearsalReview", conn);
            return (int)(await cmd.ExecuteScalarAsync())!;
        }

        // Restore only this GUID-named LocalDB fixture into another distinct fixture.
        // No operational connection strings or existing databases are accepted.
        public async Task<Fixture> RestoreCopy()
        {
            Assert.True(created);
            var copy = new Fixture();
            Assert.NotEqual(Name, copy.Name);
            var directory = Directory.CreateTempSubdirectory("rac-delegation-restore-");
            copy.restoredDirectory = directory;
            var backup = Path.Combine(directory.FullName, "source.bak");
            static string Q(string value) => "N'" + value.Replace("'", "''") + "'";
            try
            {
                await using var master = Connection(true);
                await master.OpenAsync();
                async Task Execute(string sql)
                {
                    await using var command = new SqlCommand(sql, master) { CommandTimeout = 120 };
                    await command.ExecuteNonQueryAsync();
                }

                await using (var guard = new SqlCommand("SELECT DB_ID(@target)", master))
                {
                    guard.Parameters.AddWithValue("@target", copy.Name);
                    Assert.Equal(DBNull.Value, await guard.ExecuteScalarAsync());
                }
                await Execute($"BACKUP DATABASE [{Name}] TO DISK={Q(backup)} WITH COPY_ONLY, INIT, CHECKSUM");
                await Execute($"RESTORE VERIFYONLY FROM DISK={Q(backup)} WITH CHECKSUM");
                var moves = new List<string>();
                await using (var files = new SqlCommand($"RESTORE FILELISTONLY FROM DISK={Q(backup)}", master))
                await using (var rows = await files.ExecuteReaderAsync())
                {
                    while (await rows.ReadAsync())
                        moves.Add("MOVE " + Q(rows.GetString(0)) + " TO " +
                            Q(Path.Combine(directory.FullName, $"restored-{moves.Count}.db")));
                }
                Assert.True(moves.Count >= 2);
                // The name was generated internally and verified absent. If a partial
                // restore fails, DisposeAsync can remove only this attempted fixture.
                copy.created = true;
                await Execute($"RESTORE DATABASE [{copy.Name}] FROM DISK={Q(backup)} WITH CHECKSUM, RECOVERY, {string.Join(", ", moves)}");
                await Execute($"DBCC CHECKDB([{copy.Name}]) WITH NO_INFOMSGS, ALL_ERRORMSGS");
                return copy;
            }
            catch
            {
                await copy.DisposeAsync();
                throw;
            }
        }
        public async ValueTask DisposeAsync()
        {
            if (created)
            {
                await using var master = Connection(true);
                await master.OpenAsync();
                await using var drop = new SqlCommand($"IF DB_ID(@db) IS NOT NULL DROP DATABASE [{Name}]", master);
                drop.Parameters.AddWithValue("@db", Name);
                await drop.ExecuteNonQueryAsync();
                await using var check = new SqlCommand("SELECT DB_ID(@db)", master);
                check.Parameters.AddWithValue("@db", Name);
                Assert.Equal(DBNull.Value, await check.ExecuteScalarAsync());
            }
            restoredDirectory?.Delete(true);
        }
    }

    private static void NoAuthority(Outcome result)
    {
        Assert.False(result.IdentityVerified);
        Assert.False(result.GrantsPermission);
        Assert.False(result.TradingAuthorized);
    }

    [Theory]
    [InlineData("REVOKE", "REVOKED")]
    [InlineData("RISK_VETO", "VETOED")]
    public async Task RestartReplaysApprovalAndTerminalDecision(string terminal, string state)
    {
        await using var f = await Fixture.Create();
        var proof = Proof();
        var actions = new[] {"PROPOSE", "TECHNICAL_APPROVE", "RISK_APPROVE", "OWNER_APPROVE"};
        var commands = actions.Select((action,i) => Event(proof,action,i)).ToArray();
        for (var i=0;i<commands.Length;i++)
        {
            var accepted = await f.Store().ApplyAsync(commands[i], Now.AddSeconds(i));
            Assert.True(accepted.Accepted);
            Assert.Equal(i+1, accepted.Version);
            NoAuthority(accepted);
        }
        var eligible = await f.Store().InspectAsync(proof, Now.AddSeconds(5));
        Assert.True(eligible.CanRehearse);
        NoAuthority(eligible);
        var decision = Event(proof, terminal, 4);
        Assert.True((await f.Store().ApplyAsync(decision, Now.AddSeconds(6))).Accepted);
        var replay = await f.Store().ApplyAsync(commands[0], Now.AddSeconds(7));
        Assert.True(replay.Replay);
        Assert.False(replay.CanRehearse);
        Assert.Equal(state, replay.State);
        Assert.Equal(5, replay.Audit.Count);
        Assert.Equal(decision.EventId,replay.Audit[4].EventId);
        Assert.False((await f.Store().InspectAsync(proof, Now.AddSeconds(8))).CanRehearse);
        Assert.Equal("INVALID_TRANSITION",(await f.Store().ApplyAsync(Event(proof,"OWNER_APPROVE",5),Now.AddSeconds(9))).Code);
        Assert.Equal(5, await f.Count());
        NoAuthority(replay);
    }

    [Fact]
    public async Task RejectedReadClockFloorPersistsAcrossInstances()
    {
        await using var f = await Fixture.Create();
        var p = Proof();
        Assert.True((await f.Store().ApplyAsync(Event(p,"PROPOSE",0),Now)).Accepted);
        Assert.False((await f.Store().InspectAsync(null,Now.AddSeconds(20))).CanRehearse);
        var back = await f.Store().ApplyAsync(Event(p,"TECHNICAL_APPROVE",1),Now.AddSeconds(10));
        Assert.Equal("CLOCK_ROLLBACK",back.Code);
        Assert.Equal(1,await f.Count());
        var expired = await f.Store().ApplyAsync(Event(p,"TECHNICAL_APPROVE",1),Now.AddMinutes(10));
        Assert.Equal("EXPIRED",expired.Code);
        Assert.Equal("CLOCK_ROLLBACK",(await f.Store().InspectAsync(p,Now.AddMinutes(9))).Code);
        NoAuthority(expired);
    }

    [Fact]
    public async Task CompetingInstancesUseTransactionalCasAndReplay()
    {
        await using var f = await Fixture.Create();
        var p = Proof();
        var first=Event(p,"PROPOSE",0);
        var second=Event(p,"PROPOSE",0);
        var results = await Task.WhenAll(f.Store().ApplyAsync(first,Now),f.Store().ApplyAsync(second,Now));
        var winner=Assert.Single(results,x=>x.Accepted);
        Assert.Equal("VERSION_MISMATCH",Assert.Single(results,x=>!x.Accepted).Code);
        var winningCommand = winner.Audit[0].EventId == first.EventId ? first : second;
        var replay=await f.Store().ApplyAsync(winningCommand,Now);
        Assert.True(replay.Replay);
        Assert.False(replay.Accepted);
        var conflict=await f.Store().ApplyAsync(winningCommand with {ExpectedVersion=1},Now);
        Assert.Equal("EVENT_CONFLICT",conflict.Code);
        Assert.Equal(1,await f.Count());
    }

    [Fact]
    public async Task AppendAndCheckpointRollbackTogether()
    {
        await using var f = await Fixture.Create();
        var p=Proof();
        var command=Event(p,"PROPOSE",0);
        await f.Sql("CREATE TRIGGER dbo.FailFixtureHead ON dbo.DelegationRehearsalHead AFTER UPDATE AS BEGIN SET NOCOUNT ON; THROW 51002,'Synthetic failure',1; END");
        await Assert.ThrowsAsync<SqlException>(()=>f.Store().ApplyAsync(command,Now));
        Assert.Equal(0,await f.Count());
        await f.Sql("DROP TRIGGER dbo.FailFixtureHead");
        Assert.True((await f.Store().ApplyAsync(command,Now)).Accepted);
        Assert.Equal(1,await f.Count());
    }

    [Theory]
    [InlineData("DELETE FROM dbo.DelegationRehearsalJournal")]
    [InlineData("UPDATE dbo.DelegationRehearsalJournal SET Payload=N'{}'")]
    [InlineData("UPDATE dbo.DelegationRehearsalHead SET HeadDigest=REPLICATE('f',64)")]
    public async Task InconsistentJournalFailsClosed(string damage)
    {
        await using var f = await Fixture.Create();
        var p = Proof();
        Assert.True((await f.Store().ApplyAsync(Event(p,"PROPOSE",0),Now)).Accepted);
        await f.Sql(damage);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>f.Store().InspectAsync(p,Now.AddSeconds(1)));
    }

    [Fact]
    public void EmptyFixtureIdCannotOpenAnyDatabase() =>
        Assert.Throws<ArgumentException>(()=>new RacIsolatedDelegationSqlJournal(Guid.Empty));


    private const string Artifact = "synthetic collective review fixture";
    private static TaskProof ReviewProof() => Proof() with
    {
        ArtifactDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Artifact))).ToLowerInvariant()
    };

    private static RacIsolatedDelegationReviewExecutor.Request Review(TaskProof p) =>
        new(Guid.NewGuid(), p, p.TechnicalReviewer, Artifact);

    private static async Task Approve(Fixture f, TaskProof p)
    {
        var actions = new[] { "PROPOSE", "TECHNICAL_APPROVE", "RISK_APPROVE", "OWNER_APPROVE" };
        for (var i = 0; i < actions.Length; i++)
            Assert.True((await f.Store().ApplyAsync(Event(p, actions[i], i), Now.AddSeconds(i))).Accepted);
    }

    private static RacIsolatedDelegationReviewExecutor Executor(Fixture f) => new(f.Store());

    private static void ReviewDenied(RacIsolatedDelegationReviewExecutor.Result result, string code)
    {
        Assert.Equal(code, result.Code);
        Assert.False(result.Executed);
        Assert.False(result.Replay);
        Assert.Null(result.Review);
        Assert.False(result.IdentityVerified);
        Assert.False(result.GrantsPermission);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public async Task ApprovedExactArtifactReviewIsDurableAndAtMostOnce()
    {
        await using var f = await Fixture.Create();
        var p = ReviewProof();
        await f.SeedCredentials(p);
        await Approve(f, p);
        var request = Review(p);
        var result = await Executor(f).RunAsync(request, Now.AddSeconds(4));
        Assert.Equal("REVIEW_EXECUTED", result.Code);
        Assert.True(result.Executed);
        Assert.False(result.Replay);
        Assert.False(result.IdentityVerified);
        Assert.False(result.GrantsPermission);
        Assert.False(result.TradingAuthorized);
        Assert.NotNull(result.Review);
        Assert.Equal(Guid.Parse(p.Proposal.TaskId), result.Review.TaskId);
        Assert.Equal(p.TechnicalReviewer.CredentialId, result.Review.CredentialId);
        Assert.Equal(p.ArtifactDigest, result.Review.ArtifactDigest);
        Assert.Equal(4L, result.Review.DelegationVersion);
        var replay = await Executor(f).RunAsync(request, Now.AddSeconds(5));
        Assert.True(replay.Replay);
        Assert.False(replay.Executed);
        Assert.Equal(result.Review, replay.Review);
        ReviewDenied(await Executor(f).RunAsync(Review(p), Now.AddSeconds(6)), "REVIEW_ALREADY_EXECUTED");
        Assert.Equal(1, await f.ReviewCount());
        Assert.Equal(4, await f.Count());
    }

    [Fact]
    public async Task VerifiedBackupRestoresReceiptAndIndependentReplayState()
    {
        await using var source = await Fixture.Create();
        var proof = ReviewProof();
        await source.SeedCredentials(proof);
        await Approve(source, proof);
        var request = Review(proof);
        var original = await Executor(source).RunAsync(request, Now.AddSeconds(4));
        Assert.True(original.Executed);

        await using var restored = await source.RestoreCopy();
        var replay = await Executor(restored).RunAsync(request, Now.AddSeconds(5));
        Assert.True(replay.Replay);
        Assert.False(replay.Executed);
        Assert.Equal(original.Review, replay.Review);
        Assert.False(replay.IdentityVerified);
        Assert.False(replay.GrantsPermission);
        Assert.False(replay.TradingAuthorized);
        ReviewDenied(await Executor(restored).RunAsync(Review(proof), Now.AddSeconds(6)), "REVIEW_ALREADY_EXECUTED");
        Assert.Equal(1, await restored.ReviewCount());
        Assert.Equal(4, await restored.Count());

        Assert.True((await restored.Store().ApplyAsync(Event(proof, "REVOKE", 4), Now.AddSeconds(7))).Accepted);
        ReviewDenied(await Executor(restored).RunAsync(request, Now.AddSeconds(8)), "NOT_ELIGIBLE");
        Assert.Equal(5, await restored.Count());
        // Changes to the restored copy must not mutate the distinct source.
        Assert.True((await Executor(source).RunAsync(request, Now.AddSeconds(8))).Replay);
        Assert.Equal(4, await source.Count());
    }

    [Theory]
    [InlineData("REVOKE")]
    [InlineData("RISK_VETO")]
    public async Task VerifiedBackupAfterTerminalDecisionPreservesClockAndDeniesReceiptReplay(string action)
    {
        await using var source = await Fixture.Create();
        var proof = ReviewProof();
        await source.SeedCredentials(proof);
        await Approve(source, proof);
        var request = Review(proof);
        Assert.True((await Executor(source).RunAsync(request, Now.AddSeconds(4))).Executed);
        Assert.True((await source.Store().ApplyAsync(Event(proof, action, 4), Now.AddSeconds(5))).Accepted);
        ReviewDenied(await Executor(source).RunAsync(request, Now.AddSeconds(8)), "NOT_ELIGIBLE");

        await using var restored = await source.RestoreCopy();
        ReviewDenied(await Executor(restored).RunAsync(request, Now.AddSeconds(7)), "CLOCK_ROLLBACK");
        ReviewDenied(await Executor(restored).RunAsync(request, Now.AddSeconds(9)), "NOT_ELIGIBLE");
        Assert.Equal(1, await restored.ReviewCount());
        Assert.Equal(5, await restored.Count());
        Assert.Equal(5, await source.Count());
    }

    [Fact]
    public async Task VerifiedBackupPreservesRevokedCredentialAndDeniesReceiptReplay()
    {
        await using var source = await Fixture.Create();
        var proof = ReviewProof();
        await source.SeedCredentials(proof);
        await Approve(source, proof);
        var request = Review(proof);
        Assert.True((await Executor(source).RunAsync(request, Now.AddSeconds(4))).Executed);
        await source.RevokeCredential(proof.TechnicalReviewer.CredentialId);

        await using var restored = await source.RestoreCopy();
        ReviewDenied(await Executor(restored).RunAsync(request, Now.AddSeconds(5)), "FIXTURE_CREDENTIAL_INVALID");
        Assert.Equal(1, await restored.ReviewCount());
        Assert.Equal(4, await restored.Count());
    }

    [Fact]
    public async Task NoApprovalOrWrongActorOrArtifactCannotExecute()
    {
        await using var f = await Fixture.Create();
        var p = ReviewProof();
        await f.SeedCredentials(p);
        var request = Review(p);
        ReviewDenied(await Executor(f).RunAsync(request, Now), "NOT_ELIGIBLE");
        await Approve(f, p);
        var now = Now.AddSeconds(4);
        ReviewDenied(await Executor(f).RunAsync(request with { Actor = p.Requester }, now), "EXECUTOR_MISMATCH");
        ReviewDenied(await Executor(f).RunAsync(request with { Actor = p.TechnicalReviewer with { CredentialId = Guid.NewGuid() } }, now), "EXECUTOR_MISMATCH");
        ReviewDenied(await Executor(f).RunAsync(request with { Artifact = Artifact + "x" }, now), "ARTIFACT_MISMATCH");
        ReviewDenied(await Executor(f).RunAsync(request with { Artifact = "\ud800" }, now), "INVALID_ARTIFACT");
        ReviewDenied(await Executor(f).RunAsync(request with { Artifact = new string('é', 4096) }, now), "INVALID_ARTIFACT");
        Assert.Equal(0, await f.ReviewCount());
    }

    [Theory]
    [InlineData("ana")]
    [InlineData("rebeca")]
    [InlineData("carlos")]
    [InlineData("owner")]
    public async Task RevokedExactFixtureCredentialBlocksExecution(string role)
    {
        await using var f = await Fixture.Create();
        var p = ReviewProof();
        await f.SeedCredentials(p);
        await Approve(f, p);
        var target = role switch
        {
            "ana" => p.Requester, "rebeca" => p.TechnicalReviewer,
            "carlos" => p.RiskReviewer, _ => p.Owner
        };
        await f.RevokeCredential(target.CredentialId);
        ReviewDenied(await Executor(f).RunAsync(Review(p), Now.AddSeconds(4)), "FIXTURE_CREDENTIAL_INVALID");
        Assert.Equal(0, await f.ReviewCount());
    }

    [Fact]
    public async Task MissingExactCredentialCannotBeSubstituted()
    {
        await using var f = await Fixture.Create();
        var p = ReviewProof();
        await f.SeedCredentials(p with { TechnicalReviewer = p.TechnicalReviewer with { CredentialId = Guid.NewGuid() } });
        await Approve(f, p);
        ReviewDenied(await Executor(f).RunAsync(Review(p), Now.AddSeconds(4)), "FIXTURE_CREDENTIAL_INVALID");
        Assert.Equal(0, await f.ReviewCount());
    }

    [Theory]
    [InlineData("REVOKE")]
    [InlineData("RISK_VETO")]
    public async Task TerminalDelegationBlocksReceiptReplay(string action)
    {
        await using var f = await Fixture.Create();
        var p = ReviewProof();
        await f.SeedCredentials(p);
        await Approve(f, p);
        var request = Review(p);
        Assert.True((await Executor(f).RunAsync(request, Now.AddSeconds(4))).Executed);
        Assert.True((await f.Store().ApplyAsync(Event(p, action, 4), Now.AddSeconds(5))).Accepted);
        ReviewDenied(await Executor(f).RunAsync(request, Now.AddSeconds(6)), "NOT_ELIGIBLE");
        Assert.Equal(1, await f.ReviewCount());
    }

    [Fact]
    public async Task ExpiredDelegationAndClockRollbackCannotReview()
    {
        await using var f = await Fixture.Create();
        var p = ReviewProof();
        await f.SeedCredentials(p);
        await Approve(f, p);
        ReviewDenied(await Executor(f).RunAsync(Review(p), Now.AddMinutes(10)), "EXPIRED");
        ReviewDenied(await Executor(f).RunAsync(Review(p), Now.AddSeconds(5)), "CLOCK_ROLLBACK");
        Assert.Equal(0, await f.ReviewCount());
    }

    [Fact]
    public async Task ConcurrentConsumersAppendOnlyOneReceipt()
    {
        await using var f = await Fixture.Create();
        var p = ReviewProof();
        await f.SeedCredentials(p);
        await Approve(f, p);
        var at = Now.AddSeconds(4);
        var results = await Task.WhenAll(Executor(f).RunAsync(Review(p), at), Executor(f).RunAsync(Review(p), at));
        Assert.Single(results, x => x.Executed);
        ReviewDenied(Assert.Single(results, x => !x.Executed), "REVIEW_ALREADY_EXECUTED");
        Assert.Equal(1, await f.ReviewCount());
    }

    [Fact]
    public async Task ConcurrentRevocationAndReviewAreSerialized()
    {
        await using var f = await Fixture.Create();
        var p = ReviewProof();
        await f.SeedCredentials(p);
        await Approve(f, p);
        var at = Now.AddSeconds(4);
        var request = Review(p);
        var run = Executor(f).RunAsync(request, at);
        var revoke = f.Store().ApplyAsync(Event(p,"REVOKE",4),at);
        await Task.WhenAll(run, revoke);
        Assert.True((await revoke).Accepted);
        var result = await run;
        if (!result.Executed) ReviewDenied(result, "NOT_ELIGIBLE");
        Assert.Equal(result.Executed ? 1 : 0, await f.ReviewCount());
        ReviewDenied(await Executor(f).RunAsync(request,at.AddSeconds(1)), "NOT_ELIGIBLE");
    }

    [Fact]
    public async Task ReceiptRollbackAndCorruptionFailClosed()
    {
        await using var f = await Fixture.Create();
        var p = ReviewProof();
        await f.SeedCredentials(p);
        await Approve(f, p);
        var request = Review(p);
        await f.Sql("CREATE TRIGGER dbo.FailFixtureReviewHead ON dbo.DelegationRehearsalHead AFTER UPDATE AS BEGIN SET NOCOUNT ON; THROW 51003,'Synthetic review failure',1; END");
        await Assert.ThrowsAsync<SqlException>(() => Executor(f).RunAsync(request, Now.AddSeconds(4)));
        Assert.Equal(0, await f.ReviewCount());
        await f.Sql("DROP TRIGGER dbo.FailFixtureReviewHead");
        Assert.True((await Executor(f).RunAsync(request, Now.AddSeconds(4))).Executed);
        await f.Sql("UPDATE dbo.DelegationRehearsalReview SET ArtifactBytes=1");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Executor(f).RunAsync(request, Now.AddSeconds(5)));
    }
}
