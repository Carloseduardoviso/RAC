using Microsoft.EntityFrameworkCore;
using RAC.Domain;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacCollectiveMemoryRecoverySqlTests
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
        var database="RAC_COLLECTIVE_PROCESS_TEST_"+Guid.NewGuid().ToString("N");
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
                start.ArgumentList.Add(typeof(RacCollectiveMemoryRecoverySqlTests).Assembly.Location);
                start.ArgumentList.Add("/TestCaseFilter:FullyQualifiedName=RAC.Tests.RacCollectiveMemoryRecoverySqlTests.ProcessRecoveryProbe");
                start.Environment["RAC_RECOVERY_PROBE_DB"]=database;
                start.Environment["RAC_RECOVERY_PROBE_PHASE"]=phase;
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
                Assert.Equal(1,await db.CollectiveMemory.CountAsync());
                Assert.Equal(1,await db.CollectiveMemoryReviews.CountAsync());
            }
            await RunChild("recover");
            await using var check=new RacDbContext(options);
            Assert.Equal(1,await check.CollectiveMemory.CountAsync());
            Assert.Equal(1,await check.CollectiveMemoryReviews.CountAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }

    [CollectiveRecoveryProbeFact]
    public async Task ProcessRecoveryProbe()
    {
        var database=Environment.GetEnvironmentVariable("RAC_RECOVERY_PROBE_DB");
        var phase=Environment.GetEnvironmentVariable("RAC_RECOVERY_PROBE_PHASE");

        Assert.NotNull(database);
        Assert.StartsWith("RAC_COLLECTIVE_PROCESS_TEST_",database);
        Assert.True(Guid.TryParseExact(database["RAC_COLLECTIVE_PROCESS_TEST_".Length..],"N",out _));
        Assert.Contains(phase,new[]{"seed","recover"});
        var options=new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database="+database+
                ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using var db=new RacDbContext(options);
        if(phase=="seed")
        {
            await db.Database.MigrateAsync();
            var now=DateTimeOffset.UtcNow;
            db.ResearchPublications.Add(new ResearchPublicationRecord{
                Doi="10.1234/process-recovery",Title="Synthetic process evidence",AuthorsJson="[]",DiscoveredUtc=now});
            var knowledge=new ResearchKnowledgeRecord{
                Doi="10.1234/process-recovery",Category="METHOD",Term="Recovery",Evidence="Synthetic evidence",ExtractedUtc=now};
            db.ResearchKnowledge.Add(knowledge);
            await db.SaveChangesAsync();
            var id=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledge.Id,null,default);
            await new RacCollectiveMemoryReviewStore(factory).RecordAsync(new(id,"carlos","synthetic-process-risk",false),default);
        }
        else
        {
            var memory=await db.CollectiveMemory.AsNoTracking().SingleAsync();
            var origin=await new RacCollectiveMemoryProvenanceReader(factory).ReadAsync(memory.Id,default);
            var history=await new RacCollectiveMemoryHistoryReader(factory).ReadAsync(memory.Id,default);
            Assert.NotNull(origin);
            Assert.Equal("10.1234/process-recovery",origin.PublicationDoi);
            Assert.NotNull(history);
            Assert.Equal("rebeca",history.RegisteredBy);
            Assert.Equal("REJECTED",history.RecordedState);
            Assert.Equal(memory.Id,origin.MemoryId);
            Assert.Equal(memory.Id,history.MemoryId);
            Assert.Equal(origin.RegisteredBy,history.RegisteredBy);
            Assert.Equal(origin.RegisteredUtc,history.CreatedUtc);
            Assert.Equal(memory.CreatedUtc,history.CreatedUtc);
            Assert.Equal(memory.KnowledgeId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),origin.SourceId);
            Assert.Equal("KNOWLEDGE",origin.SourceType);
            var review=Assert.Single(history.Reviews);
            Assert.Equal("carlos",review.ReviewerId);
            Assert.Equal("synthetic-process-risk",review.EvidenceId);
            Assert.False(review.Approved);
            var decision=RAC.Application.RacCollectiveMemoryReview.Evaluate(memory.Id,
                history.Reviews.Select(x=>new RAC.Application.RacCollectiveMemoryReview.Review(
                    memory.Id,x.ReviewerId,x.EvidenceId,x.Approved)));
            Assert.Equal(history.RecordedState,decision.State);
            Assert.False(decision.EligibleForResearchSharing);
            Assert.False(decision.TradingAuthorized);
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
    }

    [Fact]
    public async Task RecoversPersistedMemoryWithFreshContextsAndServices()
    {
        if(!OperatingSystem.IsWindows()) return;
        var database="RAC_COLLECTIVE_RECOVERY_TEST_"+Guid.NewGuid().ToString("N");
        var connection=@"Server=(localdb)\MSSQLLocalDB;Database="+database+
            ";Integrated Security=True;TrustServerCertificate=True";
        DbContextOptions<RacDbContext> Options()=>new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(connection).Options;
        try
        {
            Guid memoryId;
            long knowledgeId;
            RacCollectiveMemoryProvenanceReader.Origin? beforeOrigin;
            RacCollectiveMemoryHistoryReader.History? beforeHistory;
            {
                var options=Options();
                await using(var db=new RacDbContext(options))
                {
                    await db.Database.MigrateAsync();
                    var now=DateTimeOffset.UtcNow;
                    db.ResearchPublications.Add(new ResearchPublicationRecord{
                        Doi="10.1234/recovery",Title="Synthetic recovery evidence",AuthorsJson="[]",DiscoveredUtc=now});
                    var knowledge=new ResearchKnowledgeRecord{
                        Doi="10.1234/recovery",Category="METHOD",Term="Recovery",Evidence="Synthetic evidence",ExtractedUtc=now};
                    db.ResearchKnowledge.Add(knowledge);
                    await db.SaveChangesAsync();
                    knowledgeId=knowledge.Id;
                }
                var factory=new Factory(options);
                memoryId=await new RacCollectiveMemoryStore(factory).RegisterAsync("rebeca",knowledgeId,null,default);
                await new RacCollectiveMemoryReviewStore(factory).RecordAsync(
                    new(memoryId,"carlos","synthetic-recovery-risk",false),default);
                beforeOrigin=await new RacCollectiveMemoryProvenanceReader(factory).ReadAsync(memoryId,default);
                beforeHistory=await new RacCollectiveMemoryHistoryReader(factory).ReadAsync(memoryId,default);
                Assert.NotNull(beforeOrigin);
                Assert.NotNull(beforeHistory);
                Assert.Equal("REJECTED",beforeHistory.RecordedState);
            }
            // Fresh options, factory and services: no original reader or tracked context reused.
            Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
            var recoveredFactory=new Factory(Options());
            var afterOrigin=await new RacCollectiveMemoryProvenanceReader(recoveredFactory).ReadAsync(memoryId,default);
            var afterHistory=await new RacCollectiveMemoryHistoryReader(recoveredFactory).ReadAsync(memoryId,default);
            Assert.Equal(beforeOrigin,afterOrigin);
            Assert.NotNull(afterHistory);
            Assert.Equal(beforeHistory.MemoryId,afterHistory.MemoryId);
            Assert.Equal(beforeHistory.RegisteredBy,afterHistory.RegisteredBy);
            Assert.Equal(beforeHistory.CreatedUtc,afterHistory.CreatedUtc);
            Assert.Equal(beforeHistory.RecordedState,afterHistory.RecordedState);
            Assert.Equal(beforeHistory.Reviews.ToArray(),afterHistory.Reviews.ToArray());
            Assert.Equal(memoryId,await new RacCollectiveMemoryStore(recoveredFactory)
                .RegisterAsync("ana",knowledgeId,null,default));
            await using var check=new RacDbContext(Options());
            Assert.Equal(1,await check.CollectiveMemory.CountAsync());
            Assert.Equal(1,await check.CollectiveMemoryReviews.CountAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(Options());
            await db.Database.EnsureDeletedAsync();
        }
    }
}

public sealed class CollectiveRecoveryProbeFactAttribute:FactAttribute
{
    public CollectiveRecoveryProbeFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_RECOVERY_PROBE_DB") is null &&
           Environment.GetEnvironmentVariable("RAC_RECOVERY_PROBE_PHASE") is null)
            Skip="Invoked only by the independent collective recovery test.";
    }
}