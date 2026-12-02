using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacIndividualMemoryRecoverySqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    // Both child invocations use the same disposable database, never the operational API.
    [Fact]
    public async Task RecoveryAcrossIndependentTestHosts()
    {
        if(!OperatingSystem.IsWindows()) return;
        var database="RAC_INDIVIDUAL_PROCESS_TEST_"+Guid.NewGuid().ToString("N");
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database="+database+
            ";Integrated Security=True;TrustServerCertificate=True";
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(connection).Options;
        try
        {
            async Task RunChild(string phase)
            {
                var start=new System.Diagnostics.ProcessStartInfo("dotnet"){
                    UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
                start.ArgumentList.Add("vstest");
                start.ArgumentList.Add(typeof(RacIndividualMemoryRecoverySqlTests).Assembly.Location);
                start.ArgumentList.Add("/TestCaseFilter:FullyQualifiedName=RAC.Tests.RacIndividualMemoryRecoverySqlTests.ProcessRecoveryProbe");
                start.Environment["RAC_INDIVIDUAL_PROBE_DB"]=database;
                start.Environment["RAC_INDIVIDUAL_PROBE_PHASE"]=phase;
                var results=Path.Combine(Path.GetTempPath(),"RAC_RECOVERY_TRX_"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(results);
                try
                {
                    start.ArgumentList.Add("/ResultsDirectory:"+results);
                    start.ArgumentList.Add("/Logger:trx;LogFileName=probe.trx");
                    using var child=System.Diagnostics.Process.Start(start)!;
                    var stdout=child.StandardOutput.ReadToEndAsync();
                    var stderr=child.StandardError.ReadToEndAsync();
                    using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
                    try { await child.WaitForExitAsync(timeout.Token); }
                    finally { if(!child.HasExited){child.Kill(true);await child.WaitForExitAsync();} }
                    var output=await stdout+await stderr;
                    Assert.True(child.ExitCode==0,output);
                    var report=System.Xml.Linq.XDocument.Load(Path.Combine(results,"probe.trx"));
                    var result=Assert.Single(report.Descendants(),x=>x.Name.LocalName=="UnitTestResult");
                    Assert.Equal("Passed",(string?)result.Attribute("outcome"));
                    Assert.EndsWith(".ProcessRecoveryProbe",(string?)result.Attribute("testName"));
                }
                finally { Directory.Delete(results,true); }
            }
            await RunChild("seed");
            await using(var db=new RacDbContext(options))
            {
                Assert.Equal(1,await db.AgentMessages.CountAsync());
                Assert.Equal(1,await db.AgentTasks.CountAsync());
            }
            await RunChild("recover");
            await using var check=new RacDbContext(options);
            Assert.Equal(1,await check.AgentMessages.CountAsync());
            Assert.Equal(1,await check.AgentTasks.CountAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

    [IndividualRecoveryProbeFact]
    public async Task ProcessRecoveryProbe()
    {
        var database=Environment.GetEnvironmentVariable("RAC_INDIVIDUAL_PROBE_DB");
        var phase=Environment.GetEnvironmentVariable("RAC_INDIVIDUAL_PROBE_PHASE");
        Assert.NotNull(database);
        const string prefix="RAC_INDIVIDUAL_PROCESS_TEST_";
        Assert.StartsWith(prefix,database);
        Assert.True(Guid.TryParseExact(database[prefix.Length..],"N",out _));
        Assert.Contains(phase,new[]{"seed","recover"});
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+database+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var id=Guid.Parse("11111111-2222-3333-4444-555555555555");
        var messageId=Guid.Parse("22222222-3333-4444-5555-666666666666");
        var now=new DateTimeOffset(2026,5,1,0,0,0,TimeSpan.Zero);
        await using var db=new RacDbContext(options);
        if(phase=="seed")
        {
            await db.Database.MigrateAsync();
            db.AgentMessages.Add(new RacAgentMessageRecord{Id=messageId,CorrelationId=id,
                Sender="daniel",Recipient="rebeca",Kind="Report",Content="Synthetic recovery",CreatedUtc=now});
            db.AgentTasks.Add(new RacAgentTaskRecord{Id=id,Leader="rebeca",Specialist="daniel",
                Description="Synthetic recovery",Status="Completed",Attempts=1,UpdatedUtc=now});
            await db.SaveChangesAsync();
        }
        else
        {
            var snapshot=await new RacIndividualMemoryReader(new Factory(options)).ReadSnapshotAsync("daniel",10,default);
            Assert.Equal("daniel",snapshot.MemberId);
            Assert.Equal(new RacIndividualMemoryReader.Entry(messageId,id,"daniel","rebeca","Report",now),Assert.Single(snapshot.Messages));
            Assert.Equal(new RacIndividualMemoryReader.TaskEntry(id,"rebeca","daniel","Completed",1,now),Assert.Single(snapshot.Tasks));
            var unrelated=await new RacIndividualMemoryReader(new Factory(options)).ReadSnapshotAsync("carlos",10,default);
            Assert.Empty(unrelated.Messages);
            Assert.Empty(unrelated.Tasks);
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
    }
}

public sealed class IndividualRecoveryProbeFactAttribute:FactAttribute
{
    public IndividualRecoveryProbeFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_INDIVIDUAL_PROBE_DB") is null &&
           Environment.GetEnvironmentVariable("RAC_INDIVIDUAL_PROBE_PHASE") is null)
            Skip="Invoked only by the independent recovery test.";
    }
}