using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacSyntheticBackupRestoreTests
{
    [Fact]
    public async Task Fresh_localdb_backup_restores_into_distinct_database_and_reconciles()
    {
        if (!OperatingSystem.IsWindows()) return;

        var suffix = Guid.NewGuid().ToString("N");
        var source = "RAC_RESTORE_SRC_" + suffix;
        var target = "RAC_RESTORE_DST_" + suffix;
        const string master = @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;TrustServerCertificate=True";
        var directory = Directory.CreateTempSubdirectory("rac-restore-synthetic-");
        var backup = Path.Combine(directory.FullName, "source.bak");
        var marker = "synthetic-" + suffix;
        string Q(string s) => "N'" + s.Replace("'", "''") + "'";
        DbContextOptions<RacDbContext> Options(string database) =>
            new DbContextOptionsBuilder<RacDbContext>()
                .UseSqlServer(master.Replace("Database=master", "Database=" + database) + ";Pooling=False").Options;

        await using var sql = new SqlConnection(master + ";Pooling=False");
        await sql.OpenAsync();
        async Task Execute(string statement)
        {
            await using var command = new SqlCommand(statement, sql) { CommandTimeout = 120 };
            await command.ExecuteNonQueryAsync();
        }

        try
        {
            await using (var db = new RacDbContext(Options(source)))
            {
                await db.Database.MigrateAsync();
                db.OrganizationMembers.Add(new RacOrganizationMember
                {
                    Id = marker, Name = "Synthetic restore marker", Role = "TEST_ROLE",
                    State = "REGISTERED", CreatedUtc = DateTimeOffset.UtcNow
                });
                await db.SaveChangesAsync();
                Assert.Empty(await db.TestnetOrders.ToListAsync());
                Assert.Empty(await db.PaperAccounts.ToListAsync());
            }

            await Execute($"BACKUP DATABASE [{source}] TO DISK={Q(backup)} WITH INIT, CHECKSUM");
            await Execute($"RESTORE VERIFYONLY FROM DISK={Q(backup)} WITH CHECKSUM");
            var moves = new List<string>();
            await using (var command = new SqlCommand($"RESTORE FILELISTONLY FROM DISK={Q(backup)}", sql))
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                    moves.Add("MOVE " + Q(reader.GetString(0)) + " TO " +
                        Q(Path.Combine(directory.FullName, $"restored-{moves.Count}.db")));
            }
            Assert.True(moves.Count >= 2);
            await Execute($"RESTORE DATABASE [{target}] FROM DISK={Q(backup)} WITH CHECKSUM, RECOVERY, {string.Join(", ", moves)}");
            await Execute($"DBCC CHECKDB([{target}]) WITH NO_INFOMSGS, ALL_ERRORMSGS");
            await using (var restored = new RacDbContext(Options(target)))
            {
                var member = await restored.OrganizationMembers.AsNoTracking().SingleAsync(x => x.Id == marker);
                Assert.Equal("REGISTERED", member.State);
                Assert.Empty(await restored.TestnetOrders.ToListAsync());
                Assert.Empty(await restored.PaperAccounts.ToListAsync());
                Assert.Empty(await restored.AgentTasks.ToListAsync());
            }
            await using (var original = new RacDbContext(Options(source)))
                Assert.True(await original.OrganizationMembers.AnyAsync(x => x.Id == marker));
        }
        finally
        {
            foreach (var database in new[] { target, source })
                await Execute($"IF DB_ID({Q(database)}) IS NOT NULL BEGIN ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END");
            directory.Delete(true);
        }
    }
}
