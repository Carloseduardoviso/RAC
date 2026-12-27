using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;
namespace RAC.Tests;
public sealed class IndependentResearchFreezeStoreSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }
    private sealed class Clock(DateTimeOffset now):TimeProvider
    {
        public DateTimeOffset Now=now;
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    private sealed class CommitFault:Microsoft.EntityFrameworkCore.Diagnostics.DbTransactionInterceptor
    {
        public bool Armed {get;set;}
        public override Task TransactionCommittedAsync(System.Data.Common.DbTransaction transaction,Microsoft.EntityFrameworkCore.Diagnostics.TransactionEndEventData eventData,CancellationToken cancellationToken=default)
        {
            if(Armed)
            {
                Armed=false;
                throw new InvalidOperationException("Simulated lost commit acknowledgement.");
            }
            return Task.CompletedTask;
        }
    }
    private sealed class ExtraAppendBeforeReceipt(DbContextOptions<RacDbContext> competitorOptions,string freezeId,DateTimeOffset now)
        :Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public int FreezeReads;
        public int EvidenceReads;
        public bool Hit;
        public bool Blocked;
        public bool Inserted;
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command,Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result,CancellationToken ct=default)
        {
            if(command.CommandText.Contains("FROM [rac].[IndependentResearchFreezes]",StringComparison.Ordinal))FreezeReads++;
            if(command.CommandText.Contains("FROM [rac].[IndependentResearchEvidence]",StringComparison.Ordinal))EvidenceReads++;
            return ValueTask.FromResult(result);
        }
        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command,Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,CancellationToken ct=default)
        {
            if(!Hit&&command.CommandText.Contains("INSERT INTO rac.ResearchApprovalUses",StringComparison.Ordinal))
            {
                Hit=true;
                // Separate connection to the *same* synthetic GUID fixture.
                // Try an invalid extra month via parametrized append. Only 1222
                // from SQL LOCK_TIMEOUT qualifies as the expected blocked insert.
                await using var competitor=new RacDbContext(competitorOptions);
                await competitor.Database.OpenConnectionAsync(ct);
                await competitor.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 0",ct);
                try
                {
                    var id=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
                    var hash=new string('C',64);var extraMonth=new DateOnly(2027,7,1);
                    await competitor.Database.ExecuteSqlInterpolatedAsync(
                        $"INSERT INTO [rac].[IndependentResearchEvidence] ([ExecutionId],[FreezeId],[SourceSha256],[Digest],[Month],[EvidenceJson],[RecordedUtc]) VALUES ({id},{freezeId},{hash},{hash},{extraMonth},{"{}"},{now})",ct);
                    Inserted=true;
                }
                catch(Microsoft.Data.SqlClient.SqlException ex) when(ex.Number==1222){Blocked=true;}
            }
            return result;
        }
    }
    [Fact]
    public async Task AuditedApprovalConsumesPersistedEvidenceOnly()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_RESEARCH_APPROVAL_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using var db=factory.CreateDbContext();
        try
        {
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE rac.ResearchApprovalUses (ApprovalId uniqueidentifier PRIMARY KEY, Reviewer nvarchar(100) NOT NULL, CohortDigest nvarchar(64) NOT NULL, ConsumedUtc datetimeoffset NOT NULL)");
            var symbols=new[]{"ABCUSDT"};var plan=ResearchExperimentPlan.Build(symbols);
            var engine=ResearchEngineCatalog.Current.Id;
            var now=new DateTimeOffset(2026,11,25,0,0,0,TimeSpan.Zero);var clock=new Clock(now);
            var historical=plan.SelectMany(row=>Enumerable.Range(5,6).Select(m=>new ResearchExecutionManifest.Evidence(row,new DateOnly(2026,m,1),new string('A',64)))).ToArray();
            var manifest=ResearchExecutionManifest.Create(symbols,engine,historical);
            var executions=new ResearchQuantitativeExecutionStore(factory);
            foreach(var item in historical)await executions.SaveAsync(item.Row,item.SourceSha256,item.Month,engine,new ResearchExperimentReplay.Result(0,0,0,0,null,0,false),now,default);
            await new ResearchExecutionManifestStore(factory).SaveAsync(symbols,engine,historical,now,default);
            var stress=plan.First(x=>x.Parameters.SlippagePctPerSide==.20m);
            var freezes=new IndependentResearchFreezeStore(factory,clock);
            var ids=await freezes.SavePairAsync(stress,manifest.Id,default);
            clock.Now=new DateTimeOffset(2027,6,1,0,0,0,TimeSpan.Zero);
            foreach(var frozen in await db.IndependentResearchFreezes.ToListAsync())
            {
                var parameters=System.Text.Json.JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(frozen.ParametersJson)!;
                var row=new ResearchExperimentPlan.Row(frozen.Symbol,parameters);
                foreach(var month in Enumerable.Range(0,6).Select(i=>new DateOnly(2026,12,1).AddMonths(i)))
                {
                    var evidence=new IndependentResearchGate.Evidence(month,(parameters.FeePctPerSide+parameters.SlippagePctPerSide)/100,6,30,10,1,false);
                    var hash=new string('B',64);var id=ResearchExperimentExecutionIdentity.Create(row,hash,month,ResearchExperimentReplay.HistoricalEngineVersion);
                    db.IndependentResearchEvidence.Add(new RAC.Domain.IndependentResearchEvidenceRecord{ExecutionId=id,FreezeId=frozen.FreezeId,SourceSha256=hash,Month=month,EvidenceJson=System.Text.Json.JsonSerializer.Serialize(evidence),Digest=IndependentResearchArchiveEvidence.Digest(id,frozen.FreezeId,evidence),RecordedUtc=clock.Now});
                }
            }
            await db.SaveChangesAsync();
            var review=await new IndependentResearchReviewReader(factory,freezes,clock).ReadAsync(stress,manifest.Id,default);
            var approval=new IndependentResearchHumanApproval.Evidence(Guid.NewGuid(),"reviewer",review.ApprovalDigest,clock.Now);
            await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(()=>IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval with {CohortDigest=new string('F',64)},"reviewer",true,stress,manifest.Id,clock));
                await Assert.ThrowsAsync<InvalidOperationException>(()=>IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval,"reviewer",false,stress,manifest.Id,clock));
                await Assert.ThrowsAsync<InvalidOperationException>(()=>IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval,"other",true,stress,manifest.Id,clock));
                var services=new Microsoft.Extensions.DependencyInjection.ServiceCollection();
                services.AddLogging();
                RAC.Api.Security.RacAuthentication.AddRacAuthentication(services,true);
                using var provider=services.BuildServiceProvider();
                var adapter=new RAC.Api.Security.IndependentResearchReviewer(provider.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationService>());
                System.Security.Claims.ClaimsPrincipal Principal(string role)=>new(new System.Security.Claims.ClaimsIdentity(new[]{new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name,"reviewer"),new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role,role)},RAC.Api.Security.RacAuthentication.Scheme));
                await Assert.ThrowsAsync<InvalidOperationException>(()=>adapter.ConsumeAsync(db,Principal(RAC.Domain.RacRoles.Operator),approval,stress,manifest.Id,clock));
                Assert.False((await adapter.ConsumeAsync(db,Principal(RAC.Domain.RacRoles.RiskReviewer),approval,stress,manifest.Id,clock)).TradingAuthorized);
                await tx.CommitAsync();
            }
            await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                var duplicate=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval,"reviewer",true,stress,manifest.Id,clock));
                Assert.Equal(2627,duplicate.Number);
                await tx.RollbackAsync();
            }
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }

    [Fact]
    public async Task CollectorResumesAfterInterruptedArchiveDownload()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_RESEARCH_APPROVAL_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using var db=factory.CreateDbContext();
        try
        {
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE rac.ResearchApprovalUses (ApprovalId uniqueidentifier PRIMARY KEY, Reviewer nvarchar(100) NOT NULL, CohortDigest nvarchar(64) NOT NULL, ConsumedUtc datetimeoffset NOT NULL)");
            var symbols=new[]{"ABCUSDT"};var plan=ResearchExperimentPlan.Build(symbols);
            var engine=ResearchEngineCatalog.Current.Id;
            var now=new DateTimeOffset(2026,12,25,0,0,0,TimeSpan.Zero);var clock=new Clock(now);
            var historical=plan.SelectMany(row=>Enumerable.Range(5,6).Select(m=>new ResearchExecutionManifest.Evidence(row,new DateOnly(2026,m,1),new string('A',64)))).ToArray();
            var manifest=ResearchExecutionManifest.Create(symbols,engine,historical);
            var executions=new ResearchQuantitativeExecutionStore(factory);
            foreach(var item in historical)await executions.SaveAsync(item.Row,item.SourceSha256,item.Month,engine,new ResearchExperimentReplay.Result(0,0,0,0,null,0,false),now,default);
            await new ResearchExecutionManifestStore(factory).SaveAsync(symbols,engine,historical,now,default);
            var stress=plan.First(x=>x.Parameters.SlippagePctPerSide==.20m);
            var freezes=new IndependentResearchFreezeStore(factory,clock,IndependentResearchWindow.V2);
            var ids=await freezes.SavePairAsync(stress,manifest.Id,default);
            using var handler=new CollectionArchiveHandler();
            using var http=new HttpClient(handler);
            var collector=new IndependentResearchCollector(factory,freezes,new IndependentResearchEvidenceStore(factory,freezes,clock),new GabrielPublicArchiveClient(http),clock);
            Assert.Equal(0,await collector.CollectAsync(default));
            Assert.Equal(0,handler.Calls);
            clock.Now=new DateTimeOffset(2027,2,1,0,0,0,TimeSpan.Zero);
            await Assert.ThrowsAsync<HttpRequestException>(()=>collector.CollectAsync(default));
            Assert.Equal(0,await db.IndependentResearchEvidence.CountAsync());
            Assert.Equal(2,await collector.CollectAsync(default));
            Assert.Equal(2,await db.IndependentResearchEvidence.CountAsync());
            var calls=handler.Calls;
            Assert.Equal(0,await collector.CollectAsync(default));
            Assert.Equal(calls,handler.Calls);
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
    // ZIP metadata must be deterministic across checksum and archive requests.
    private static System.IO.Compression.ZipArchiveEntry CreateFixedEntry(System.IO.Compression.ZipArchive zip)
    {
        var entry=zip.CreateEntry("ABCUSDT-1m-2027-01.csv");
        entry.LastWriteTime=new DateTimeOffset(2027,1,1,0,0,0,TimeSpan.Zero);
        return entry;
    }

    private sealed class CollectionArchiveHandler:HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            if(Calls==1)return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
            using var stream=new MemoryStream();
            using(var zip=new System.IO.Compression.ZipArchive(stream,System.IO.Compression.ZipArchiveMode.Create,true))
            using(var writer=new StreamWriter(CreateFixedEntry(zip).Open()))
            {
                var start=new DateTimeOffset(2027,1,1,0,0,0,TimeSpan.Zero).ToUnixTimeMilliseconds()*1000;
                for(var i=0;i<31*1440;i++){var t=start+i*60000000L;writer.WriteLine($"{t},1,1,1,1,100, {t+59999999},100,1,0,0,0".Replace(", ",","));}
            }
            var bytes=stream.ToArray();
            var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            HttpContent content=request.RequestUri!.AbsolutePath.EndsWith(".CHECKSUM")?new StringContent(hash+"  ABCUSDT-1m-2027-01.zip"):new ByteArrayContent(bytes);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=content});
        }
    }

    [Fact]
    public async Task V2AuditedApprovalConsumesPersistedEvidenceOnly()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_RESEARCH_APPROVAL_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using var db=factory.CreateDbContext();
        try
        {
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE rac.ResearchApprovalUses (ApprovalId uniqueidentifier PRIMARY KEY, Reviewer nvarchar(100) NOT NULL, CohortDigest nvarchar(64) NOT NULL, ConsumedUtc datetimeoffset NOT NULL)");
            var symbols=new[]{"ABCUSDT"};var plan=ResearchExperimentPlan.Build(symbols);
            var engine=ResearchEngineCatalog.Current.Id;
            var now=new DateTimeOffset(2026,12,25,0,0,0,TimeSpan.Zero);var clock=new Clock(now);
            var historical=plan.SelectMany(row=>Enumerable.Range(5,6).Select(m=>new ResearchExecutionManifest.Evidence(row,new DateOnly(2026,m,1),new string('A',64)))).ToArray();
            var manifest=ResearchExecutionManifest.Create(symbols,engine,historical);
            var executions=new ResearchQuantitativeExecutionStore(factory);
            foreach(var item in historical)await executions.SaveAsync(item.Row,item.SourceSha256,item.Month,engine,new ResearchExperimentReplay.Result(0,0,0,0,null,0,false),now,default);
            await new ResearchExecutionManifestStore(factory).SaveAsync(symbols,engine,historical,now,default);
            var stress=plan.First(x=>x.Parameters.SlippagePctPerSide==.20m);
            var freezes=new IndependentResearchFreezeStore(factory,clock,IndependentResearchWindow.V2);
            var ids=await freezes.SavePairAsync(stress,manifest.Id,default);
            clock.Now=new DateTimeOffset(2027,7,1,0,0,0,TimeSpan.Zero);
            foreach(var frozen in await db.IndependentResearchFreezes.ToListAsync())
            {
                var parameters=System.Text.Json.JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(frozen.ParametersJson)!;
                var row=new ResearchExperimentPlan.Row(frozen.Symbol,parameters);
                foreach(var month in Enumerable.Range(0,6).Select(i=>new DateOnly(2027,1,1).AddMonths(i)))
                {
                    var evidence=new IndependentResearchGate.Evidence(month,(parameters.FeePctPerSide+parameters.SlippagePctPerSide)/100,6,30,10,1,false);
                    var hash=new string('B',64);var id=IndependentResearchArchiveEvidence.ExecutionIdentity(row,hash,month,frozen.FreezeId,IndependentResearchWindow.V2);
                    db.IndependentResearchEvidence.Add(new RAC.Domain.IndependentResearchEvidenceRecord{ExecutionId=id,FreezeId=frozen.FreezeId,SourceSha256=hash,Month=month,EvidenceJson=System.Text.Json.JsonSerializer.Serialize(evidence),Digest=IndependentResearchArchiveEvidence.Digest(id,frozen.FreezeId,evidence),RecordedUtc=clock.Now});
                }
            }
            await db.SaveChangesAsync();
            var review=await new IndependentResearchReviewReader(factory,freezes,clock).ReadAsync(stress,manifest.Id,default);
            var approval=new IndependentResearchHumanApproval.Evidence(Guid.NewGuid(),"reviewer",review.ApprovalDigest,clock.Now);
            // The audited consumer must read both frozen history and evidence
            // through its caller transaction before writing the receipt.
            // Reuse the fully synthetic V2 fixture, no external archives.
            var cs=new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(db.Database.GetDbConnection().ConnectionString){Pooling=false}.ConnectionString;
            var plain=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).Options;
            var append=new ExtraAppendBeforeReceipt(plain,ids[0],clock.Now);
            var intercepted=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(cs).AddInterceptors(append).Options;
            await using(var consumer=new RacDbContext(intercepted))
            await using(var tx=await consumer.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                var receipt=await IndependentResearchApprovalStore.ConsumeAuditedAsync(consumer,approval,"reviewer",true,stress,manifest.Id,clock,window:IndependentResearchWindow.V2);
                Assert.False(receipt.TradingAuthorized);
                Assert.True(append.Hit,"Receipt INSERT interceptor did not run.");
                Assert.False(append.Inserted,"An extra invalid cohort row entered between audit and receipt.");
                Assert.True(append.Blocked,"Serializable cohort range should block concurrent append.");
                Assert.True(append.FreezeReads>0,"Freeze audit did not use caller SQL context.");
                Assert.True(append.EvidenceReads>0,"Evidence audit did not use caller SQL context.");
                await tx.RollbackAsync();
            }
            Assert.Equal(12,await db.IndependentResearchEvidence.CountAsync());
            Assert.Equal(0,await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM rac.ResearchApprovalUses").SingleAsync());
            await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(()=>IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval with {CohortDigest=new string('F',64)},"reviewer",true,stress,manifest.Id,clock,window:IndependentResearchWindow.V2));
                await Assert.ThrowsAsync<InvalidOperationException>(()=>IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval,"reviewer",false,stress,manifest.Id,clock,window:IndependentResearchWindow.V2));
                await Assert.ThrowsAsync<InvalidOperationException>(()=>IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval,"other",true,stress,manifest.Id,clock,window:IndependentResearchWindow.V2));
                Assert.False((await IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval,"reviewer",true,stress,manifest.Id,clock,window:IndependentResearchWindow.V2)).TradingAuthorized);
                await tx.CommitAsync();
            }
            await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                var duplicate=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>IndependentResearchApprovalStore.ConsumeAuditedAsync(db,approval,"reviewer",true,stress,manifest.Id,clock,window:IndependentResearchWindow.V2));
                Assert.Equal(2627,duplicate.Number);
                await tx.RollbackAsync();
            }
            Assert.False(await db.TestnetOrders.AnyAsync());
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }

    [Fact]
    public async Task FreezeRequiresVerifiedEvidenceAndRejectsLateRegistration()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=RAC_FREEZE_TEST_"+Guid.NewGuid().ToString("N")+";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using(var db=factory.CreateDbContext())await db.Database.MigrateAsync();
            var symbols=new[]{"ABCUSDT"};
            var plan=ResearchExperimentPlan.Build(symbols);
            var engine=ResearchEngineCatalog.Current.Id;
            var now=new DateTimeOffset(2026,11,25,0,0,0,TimeSpan.Zero);
            var clock=new Clock(now);
            var store=new IndependentResearchFreezeStore(factory,clock);
            var evidence=plan.SelectMany(row=>Enumerable.Range(5,6).Select(m=>new ResearchExecutionManifest.Evidence(row,new DateOnly(2026,m,1),new string('A',64)))).ToArray();
            var manifest=ResearchExecutionManifest.Create(symbols,engine,evidence);
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.SaveAsync(plan[0],manifest.Id,default));
            var executions=new ResearchQuantitativeExecutionStore(factory);
            var result=new ResearchExperimentReplay.Result(0,0,0,0,null,0,false);
            foreach(var item in evidence)await executions.SaveAsync(item.Row,item.SourceSha256,item.Month,engine,result,now,default);
            await new ResearchExecutionManifestStore(factory).SaveAsync(symbols,engine,evidence,now,default);
            var stress=plan.First(x=>x.Parameters.SlippagePctPerSide==.20m && x.Parameters!= (plan[0].Parameters with {SlippagePctPerSide=.20m}) && x.Parameters!=(plan[1].Parameters with {SlippagePctPerSide=.20m}));
            var normal=stress with {Parameters=stress.Parameters with {SlippagePctPerSide=.05m}};
            var normalId=ResearchExperimentIdentity.Create(normal);
            await using(var db=factory.CreateDbContext())
            {
                var record=await db.ResearchQuantitativeExecutions.FirstAsync(x=>x.ConfigurationId==normalId);
                record.ResultJson=System.Text.Json.JsonSerializer.Serialize(result with {NetPct=1});
                await db.SaveChangesAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(()=>store.SavePairAsync(stress,manifest.Id,default));
                Assert.False(await db.IndependentResearchFreezes.AnyAsync());
                record.ResultJson=System.Text.Json.JsonSerializer.Serialize(result);
                await db.SaveChangesAsync();
            }
            var pairs=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>store.SavePairAsync(stress,manifest.Id,default)));
            Assert.All(pairs,pair=>Assert.Equal(pairs[0].ToArray(),pair.ToArray()));
            Assert.Equal(2,pairs[0].Distinct().Count());
            await using(var db=factory.CreateDbContext())
            {
                Assert.Equal(2,await db.IndependentResearchFreezes.CountAsync());
                Assert.All(await db.IndependentResearchFreezes.ToListAsync(),x=>Assert.Equal(now,x.FrozenUtc));
            }
            var concurrent=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>store.SaveAsync(plan[0],manifest.Id,default)));
            var id=Assert.Single(concurrent.Distinct());
            clock.Now=now.AddHours(1);
            Assert.Equal(id,await store.SaveAsync(plan[0],manifest.Id,default));
            await using(var db=factory.CreateDbContext())
            {
                var configuration=ResearchExperimentIdentity.Create(plan[0]);
                var record=await db.ResearchQuantitativeExecutions.FirstAsync(x=>x.ConfigurationId==configuration);
                record.ResultJson=System.Text.Json.JsonSerializer.Serialize(result with {NetPct=1});
                await db.SaveChangesAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(()=>store.SaveAsync(plan[0],manifest.Id,default));
            }
            await using(var db=factory.CreateDbContext())
            {
                var stored=await db.ResearchExecutionManifests.SingleAsync();
                var original=stored.EvidenceJson;
                var node=System.Text.Json.Nodes.JsonNode.Parse(original)!;
                var hashes=node["Results"]!.AsObject();
                var key=hashes.First().Key;
                var value=hashes[key]!.GetValue<string>();
                hashes.Remove(key);
                hashes.Add(new string('F',64),value);
                stored.EvidenceJson=node.ToJsonString();
                await db.SaveChangesAsync();
                var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>store.SaveAsync(plan[1],manifest.Id,default));
                Assert.Contains("Invalid manifest identity",error.Message);
                stored.EvidenceJson=original;
                await db.SaveChangesAsync();
            }
            // Simulate a stopped batch after its first committed configuration.
            using(var stopped=new CancellationTokenSource())
            {
                stopped.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.SaveAsync(plan[1],manifest.Id,stopped.Token));
            }
            // Restore the deliberately corrupted historical result before resuming.
            await using(var db=factory.CreateDbContext())
            {
                var configuration=ResearchExperimentIdentity.Create(plan[0]);
                var records=await db.ResearchQuantitativeExecutions.Where(x=>x.ConfigurationId==configuration).ToListAsync();
                foreach(var record in records) record.ResultJson=System.Text.Json.JsonSerializer.Serialize(result);
                await db.SaveChangesAsync();
            }
            Assert.Equal(id,await store.SaveAsync(plan[0],manifest.Id,default));
            var resumed=await store.SaveAsync(plan[1],manifest.Id,default);
            Assert.NotEqual(id,resumed);
            Assert.Equal(resumed,await store.SaveAsync(plan[1],manifest.Id,default));
            // Recover a legacy single configuration without rewriting its timestamp or identity.
            var legacyStress=plan.First(x=>x.Parameters.SlippagePctPerSide==.20m && x!=stress && x.Parameters!=(plan[0].Parameters with {SlippagePctPerSide=.20m}) && x.Parameters!=(plan[1].Parameters with {SlippagePctPerSide=.20m}));
            var legacyNormal=legacyStress with {Parameters=legacyStress.Parameters with {SlippagePctPerSide=.05m}};
            var legacyId=await store.SaveAsync(legacyStress,manifest.Id,default);
            var legacyTime=clock.Now;
            clock.Now=legacyTime.AddMinutes(1);
            var recovered=await store.SavePairAsync(legacyStress,manifest.Id,default);
            Assert.Equal(legacyId,recovered[0]);
            Assert.Equal(recovered.ToArray(),(await store.SavePairAsync(legacyStress,manifest.Id,default)).ToArray());
            await using(var db=factory.CreateDbContext())
            {
                var old=await db.IndependentResearchFreezes.SingleAsync(x=>x.FreezeId==legacyId);
                var companion=await db.IndependentResearchFreezes.SingleAsync(x=>x.FreezeId==recovered[1]);
                Assert.Equal(legacyTime,old.FrozenUtc);
                Assert.Equal(clock.Now,companion.FrozenUtc);
                Assert.Equal(ResearchExperimentIdentity.Create(legacyNormal),companion.ConfigurationId);
                Assert.Equal(old.ManifestId,companion.ManifestId);
                Assert.Equal(6,await db.IndependentResearchFreezes.CountAsync());
            }
            // Force a database-side insert failure after evidence validation.
            var failingStress=plan.First(x=>x.Parameters.SlippagePctPerSide==.20m && x!=stress && x!=legacyStress && x.Parameters!=(plan[0].Parameters with {SlippagePctPerSide=.20m}) && x.Parameters!=(plan[1].Parameters with {SlippagePctPerSide=.20m}));
            var failingNormal=failingStress with {Parameters=failingStress.Parameters with {SlippagePctPerSide=.05m}};
            var failingId=ResearchExperimentIdentity.Create(failingNormal);
            Assert.Matches("^[0-9A-F]{64}$",failingId);
            await using(var db=factory.CreateDbContext())
            {
                #pragma warning disable EF1003 // Test-only DDL; configuration digest validated as uppercase hexadecimal.
                await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER rac.TR_TestFreezeInsertFailure ON rac.IndependentResearchFreezes AFTER INSERT AS BEGIN SET NOCOUNT ON; IF EXISTS (SELECT 1 FROM inserted WHERE ConfigurationId = '"+failingId+"') THROW 51002, 'Injected insert failure.', 1; END");
                #pragma warning restore EF1003
                try
                {
                    var failure=await Assert.ThrowsAsync<DbUpdateException>(()=>store.SavePairAsync(failingStress,manifest.Id,default));
                    Assert.Equal(51002,Assert.IsType<Microsoft.Data.SqlClient.SqlException>(failure.InnerException).Number);
                    Assert.Equal(6,await db.IndependentResearchFreezes.CountAsync());
                }
                finally
                {
                    await db.Database.ExecuteSqlRawAsync("DROP TRIGGER rac.TR_TestFreezeInsertFailure");
                }
            }
            // Retry after the database failure has been removed.
            var retried=await store.SavePairAsync(failingStress,manifest.Id,default);
            Assert.Equal(2,retried.Distinct().Count());
            Assert.Equal(retried.ToArray(),(await store.SavePairAsync(failingStress,manifest.Id,default)).ToArray());
            await using(var db=factory.CreateDbContext())
            {
                Assert.Equal(8,await db.IndependentResearchFreezes.CountAsync());
                Assert.Equal(2,await db.IndependentResearchFreezes.CountAsync(x=>retried.Contains(x.FreezeId)));
            }
            // Simulate loss of acknowledgement after the database commits.
            var fault=new CommitFault();
            var faultOptions=new DbContextOptionsBuilder<RacDbContext>(options).AddInterceptors(fault).Options;
            var faultStore=new IndependentResearchFreezeStore(new Factory(faultOptions),clock);
            var committedStress=plan.First(x=>x.Parameters.SlippagePctPerSide==.20m && x!=stress && x!=legacyStress && x!=failingStress && x.Parameters!=(plan[0].Parameters with {SlippagePctPerSide=.20m}) && x.Parameters!=(plan[1].Parameters with {SlippagePctPerSide=.20m}));
            fault.Armed=true;
            var lost=await Assert.ThrowsAsync<InvalidOperationException>(()=>faultStore.SavePairAsync(committedStress,manifest.Id,default));
            Assert.Equal("Simulated lost commit acknowledgement.",lost.Message);
            var recoveredCommit=await store.SavePairAsync(committedStress,manifest.Id,default);
            Assert.Equal(2,recoveredCommit.Distinct().Count());
            await using(var db=factory.CreateDbContext())
            {
                Assert.Equal(10,await db.IndependentResearchFreezes.CountAsync());
                Assert.Equal(2,await db.IndependentResearchFreezes.CountAsync(x=>recoveredCommit.Contains(x.FreezeId)));
            }
            clock.Now=IndependentResearchFreeze.ValidationStart;
            await Assert.ThrowsAsync<ArgumentException>(()=>store.SaveAsync(plan[2],manifest.Id,default));
            // Audit after the registration window closes without creating or changing freezes.
            Assert.Equal(recoveredCommit.ToArray(),(await store.AuditPairAsync(committedStress,manifest.Id,default)).ToArray());
            var absent=plan.First(x=>x.Parameters.SlippagePctPerSide==.20m && x!=stress && x!=legacyStress && x!=failingStress && x!=committedStress && x.Parameters!=(plan[0].Parameters with {SlippagePctPerSide=.20m}) && x.Parameters!=(plan[1].Parameters with {SlippagePctPerSide=.20m}));
            await Assert.ThrowsAsync<InvalidOperationException>(()=>store.AuditPairAsync(absent,manifest.Id,default));
            await using(var auditDb=factory.CreateDbContext())
            {
                var config=ResearchExperimentIdentity.Create(committedStress);
                var execution=await auditDb.ResearchQuantitativeExecutions.FirstAsync(x=>x.ConfigurationId==config);
                var original=execution.ResultJson;
                execution.ResultJson=System.Text.Json.JsonSerializer.Serialize(result with {NetPct=1});
                await auditDb.SaveChangesAsync();
                try
                {
                    await Assert.ThrowsAsync<InvalidOperationException>(()=>store.AuditPairAsync(committedStress,manifest.Id,default));
                    Assert.Equal(10,await auditDb.IndependentResearchFreezes.CountAsync());
                }
                finally
                {
                    execution.ResultJson=original;
                    await auditDb.SaveChangesAsync();
                }
            }
            Assert.Equal(recoveredCommit.ToArray(),(await store.AuditPairAsync(committedStress,manifest.Id,default)).ToArray());
            await using var check=factory.CreateDbContext();
            var frozen=await check.IndependentResearchFreezes.SingleAsync(x=>x.FreezeId==id);
            Assert.Equal(id,frozen.FreezeId);
            Assert.Equal(now,frozen.FrozenUtc);
            var update=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>check.Database.ExecuteSqlRawAsync("UPDATE rac.IndependentResearchFreezes SET Symbol = 'CHANGED'"));
            Assert.Equal(51001,update.Number);
            var delete=await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>check.Database.ExecuteSqlRawAsync("DELETE FROM rac.IndependentResearchFreezes"));
            Assert.Equal(51001,delete.Number);
            await check.Entry(frozen).ReloadAsync();
            Assert.Equal(plan[0].Symbol,frozen.Symbol);
            Assert.Equal(id,frozen.FreezeId);
            Assert.Equal(now,frozen.FrozenUtc);
            Assert.Equal(10,await check.IndependentResearchFreezes.CountAsync());
            var v2=new IndependentResearchFreezeStore(factory,clock,IndependentResearchWindow.V2);
            var v2ids=await v2.SavePairAsync(stress,manifest.Id,default);
            Assert.Empty(v2ids.Intersect(pairs[0]));
            Assert.Equal(v2ids.ToArray(),(await v2.SavePairAsync(stress,manifest.Id,default)).ToArray());
            Assert.Equal(pairs[0].ToArray(),(await store.AuditPairAsync(stress,manifest.Id,default)).ToArray());
            Assert.Equal(v2ids.ToArray(),(await v2.AuditPairAsync(stress,manifest.Id,default)).ToArray());
            Assert.Equal(10,await check.IndependentResearchFreezes.CountAsync(x=>x.WindowVersion=="V1"));
            Assert.Equal(2,await check.IndependentResearchFreezes.CountAsync(x=>x.WindowVersion=="V2"));
            clock.Now=new DateTimeOffset(2027,1,1,0,0,0,TimeSpan.Zero);
            await Assert.ThrowsAsync<ArgumentException>(()=>v2.SavePairAsync(stress,manifest.Id,default));
            Assert.Equal(v2ids.ToArray(),(await v2.AuditPairAsync(stress,manifest.Id,default)).ToArray());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=factory.CreateDbContext();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
