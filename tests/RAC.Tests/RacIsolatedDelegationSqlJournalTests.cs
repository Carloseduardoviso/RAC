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

        public async ValueTask DisposeAsync()
        {
            if (!created) return;
            await using var master = Connection(true);
            await master.OpenAsync();
            await using var drop = new SqlCommand($"DROP DATABASE [{Name}]", master);
            await drop.ExecuteNonQueryAsync();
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
}
