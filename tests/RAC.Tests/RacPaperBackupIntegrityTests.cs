using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacPaperBackupIntegrityTests
{
    [Fact]
    public async Task IsolatedPaperDatabaseBackupPassesChecksumAndDbcc()
    {
        if(!OperatingSystem.IsWindows()) return;
        var name="RAC_BACKUP_VERIFY_"+Guid.NewGuid().ToString("N");
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database="+name+";Integrated Security=True;TrustServerCertificate=True";
        var backup=Path.Combine(Path.GetTempPath(),name+".bak");
        var services=new ServiceCollection();
        services.AddDbContextFactory<RacDbContext>(o=>o.UseSqlServer(connection));
        await using var provider=services.BuildServiceProvider();
        var factory=provider.GetRequiredService<IDbContextFactory<RacDbContext>>();
        try
        {
            await using(var db=await factory.CreateDbContextAsync())
            {
                await db.Database.MigrateAsync();
                Assert.Empty(await db.TestnetOrders.ToListAsync());
                Assert.Empty(await db.PaperAccounts.ToListAsync());
                Assert.Empty(await db.AgentTasks.ToListAsync());
            }
            await using var sql=new SqlConnection(@"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;TrustServerCertificate=True");
            await sql.OpenAsync();
            await using(var command=sql.CreateCommand())
            {
                command.CommandTimeout=120;
                command.CommandText=$"BACKUP DATABASE [{name}] TO DISK=N'{backup}' WITH INIT, CHECKSUM; RESTORE VERIFYONLY FROM DISK=N'{backup}' WITH CHECKSUM; DBCC CHECKDB([{name}]) WITH NO_INFOMSGS;";
                await command.ExecuteNonQueryAsync();
            }
            Assert.True(File.Exists(backup));
            Assert.True(new FileInfo(backup).Length>0);
        }
        finally
        {
            await using var sql=new SqlConnection(@"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;TrustServerCertificate=True");
            await sql.OpenAsync();
            await using var drop=sql.CreateCommand();
            drop.CommandText=$"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END";
            await drop.ExecuteNonQueryAsync();
            if(File.Exists(backup)) File.Delete(backup);
        }
    }
}
