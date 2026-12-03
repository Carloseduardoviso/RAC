using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacCollectiveEvidenceReplayInspectionSqlTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext> { public RacDbContext CreateDbContext()=>new(options); }
    private sealed class Handler(byte[] archive,string scenario):HttpMessageHandler
    {
        public int Calls;
        public TaskCompletionSource Started {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            if(scenario=="concurrent" && Calls==1)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(ct);
            }
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Equal("data.binance.vision",request.RequestUri!.Host);
            Assert.Null(request.Headers.Authorization);
            if(scenario=="http") return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var name="ABCUSDT-1m-2026-05.zip";
            var checksum=request.RequestUri.AbsolutePath.EndsWith(".CHECKSUM");
            var hash=Convert.ToHexString(SHA256.HashData(archive));
            HttpContent content=checksum
                ? new StringContent(hash+"  "+name)
                : new ByteArrayContent(scenario=="corrupt"?new byte[]{1,2,3}:archive);
            return new HttpResponseMessage(HttpStatusCode.OK){Content=content};
        }
    }

    [Theory]
    [InlineData("valid",true,2)]
    [InlineData("hash",false,2)]
    [InlineData("corrupt",false,2)]
    [InlineData("result",false,2)]
    [InlineData("http",false,1)]
    [InlineData("period",false,0)]
    [InlineData("engine",false,0)]
    [InlineData("concurrent",true,2)]
    public async Task VerifiesPublicReplayWithoutTradingAccess(string scenario,bool expected,int calls)
    {
        if(!OperatingSystem.IsWindows()) return;
        var row=ResearchExperimentPlan.Build(["ABCUSDT"])[0];
        var month=new DateOnly(2026,scenario=="period"?4:5,1);
        const int count=31*1440;
        using var stream=new MemoryStream();
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
        using(var writer=new StreamWriter(zip.CreateEntry("ABCUSDT-1m-2026-05.csv").Open()))
        {
            var start=new DateTimeOffset(2026,5,1,0,0,0,TimeSpan.Zero).ToUnixTimeMilliseconds()*1000;
            for(var i=0;i<count;i++)
            {
                var t=start+i*60000000L;
                writer.WriteLine(FormattableString.Invariant($"{t},100,100,100,100,10000,{t+59999999},1000000,1,0,0,0"));
            }
        }
        var archive=stream.ToArray();
        var hash=scenario=="hash"?new string('0',64):Convert.ToHexString(SHA256.HashData(archive));
        var engine=scenario=="engine"?"REPLAY_V2":ResearchExperimentReplay.HistoricalEngineVersion;
        var result=ResearchExperimentReplay.Run(Enumerable.Repeat(new ResearchExperimentReplay.Minute(100,100,1000000),count).ToArray(),row.Parameters);
        if(scenario=="result") result=result with {NetPct=result.NetPct+1};
        var record=new ResearchQuantitativeExecutionRecord{
            ConfigurationId=ResearchExperimentIdentity.Create(row),
            ExecutionId=ResearchExperimentExecutionIdentity.Create(row,hash,month,engine),
            SourceSha256=hash,Symbol=row.Symbol,Month=month,EngineVersion=engine,
            ParametersJson=JsonSerializer.Serialize(row.Parameters),ResultJson=JsonSerializer.Serialize(result)};
        using var handler=new Handler(archive,scenario);
        using var http=new HttpClient(handler);
        var verifier=new RacCollectivePublicReplay(new GabrielPublicArchiveClient(http));
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_COLLECTIVE_REPLAY_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        try
        {
            await using(var db=new RacDbContext(options))
            {
                await db.Database.MigrateAsync();
                record.RecordedUtc=DateTimeOffset.UtcNow;
                db.ResearchQuantitativeExecutions.Add(record);
                await db.SaveChangesAsync();
            }
            var id=await new RacCollectiveMemoryStore(factory).RegisterAsync("gabriel",null,record.ExecutionId,default);
            var service=new RacCollectiveEvidenceReplayInspection(factory,verifier);
            await using(var db=new RacDbContext(options))
            {
                var ana=await db.OrganizationMembers.SingleAsync(x=>x.Id=="ana");
                ana.State="ACTIVE";
                await db.SaveChangesAsync();
            }
            var binding=new RacCollectiveReviewBinding(factory);
            var missing=await binding.InspectBoundReplayAsync(id,"ana","execution:wrong",verifier,default);
            Assert.Equal("SOURCE_MISSING",missing.SourceStatus);
            Assert.Equal(0,handler.Calls);
            var publicMissing=await binding.InspectBoundPublicReplayAsync(id,"ana","execution:wrong",default);
            Assert.Equal("SOURCE_MISSING",publicMissing.SourceStatus);
            Assert.False(publicMissing.SharingAuthorized);
            var wrongSnapshot=await service.InspectAsync(id,default,new string('0',64));
            Assert.Equal("SOURCE_MISSING",wrongSnapshot.SourceStatus);
            Assert.Equal(0,handler.Calls);
            if(scenario=="concurrent")
            {
                var replayTask=binding.InspectBoundReplayAsync(id,"ana","execution:"+record.ExecutionId,verifier,default);
                await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await using(var mutate=new RacDbContext(options))
                {
                    var source=await mutate.ResearchQuantitativeExecutions.SingleAsync(x=>x.ExecutionId==record.ExecutionId);
                    source.ResultJson=source.ResultJson+" ";
                    await mutate.SaveChangesAsync();
                }
                handler.Release.TrySetResult();
                var concurrentResult=await replayTask;
                Assert.Equal("SOURCE_MISSING",concurrentResult.SourceStatus);
                Assert.False(concurrentResult.TradingAuthorized);
                Assert.False(concurrentResult.SharingAuthorized);
                Assert.Equal(2,handler.Calls);
                return;
            }
            var resultClassification=await binding.InspectBoundReplayAsync(id,"ana","execution:"+record.ExecutionId,verifier,default);
            Assert.Equal("SOURCE_EXISTS",resultClassification.SourceStatus);
            Assert.Equal(expected?"REPORTED_VERIFIED":"NOT_ESTABLISHED",resultClassification.IntegrityStatus);
            Assert.Equal(expected?"REPORTED_REPRODUCED":"NOT_ESTABLISHED",resultClassification.ReplayStatus);
            Assert.Equal("NOT_ESTABLISHED",resultClassification.ScientificStatus);
            Assert.Equal("NOT_ESTABLISHED",resultClassification.ReviewStatus);
            Assert.False(resultClassification.SharingAuthorized);
            Assert.False(resultClassification.TradingAuthorized);
            Assert.Equal(calls,handler.Calls);
            Assert.Equal("SOURCE_MISSING",(await service.InspectAsync(Guid.NewGuid(),default)).SourceStatus);
            await Assert.ThrowsAsync<OperationCanceledException>(()=>service.InspectAsync(id,new CancellationToken(true)));
            Assert.Equal(calls,handler.Calls);
            var scientific=new RacScientificEvidenceVerifier(binding);
            var assessment=new RacScientificReviewChecklist.Assessment("h","m","d","r","l","i","a");
            var integrated=await scientific.InspectReplayCoreAsync(id,"ana","execution:"+record.ExecutionId,assessment,verifier,default);
            Assert.Equal("DOCUMENTED_UNVERIFIED",integrated.Assessment.State);
            Assert.Equal(expected?"REPORTED_REPRODUCED":"NOT_ESTABLISHED",integrated.Replay.ReplayStatus);
            Assert.False(integrated.Assessment.ScientificValidated);
            Assert.False(integrated.Assessment.SharingAuthorized);
            Assert.False(integrated.Replay.TradingAuthorized);
            Assert.Equal(calls*2,handler.Calls);
            var incomplete=await scientific.InspectReplayCoreAsync(id,"ana","execution:"+record.ExecutionId,assessment with {Hypothesis=null},verifier,default);
            Assert.Equal("INCOMPLETE",incomplete.Assessment.State);
            Assert.Equal(calls*2,handler.Calls);
            await using var check=new RacDbContext(options);
            Assert.Equal(1,await check.CollectiveMemory.CountAsync());
            Assert.False(await check.CollectiveMemoryReviews.AnyAsync());
            Assert.False(await check.TestnetOrders.AnyAsync());
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}