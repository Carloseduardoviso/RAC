using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Tests;

// Explicit opt-in: a durable LOCAL research-only database. This does not
// touch RAC_Isolated, trading credentials, orders, or the operational API.
public sealed class RacStage07V2FreezeFactAttribute : FactAttribute
{
    public RacStage07V2FreezeFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_STAGE07_V2_FREEZE")!="1")
            Skip="Explicit prospective research freeze opt-in required.";
    }
}

public sealed class RacStage07V2FreezeLiveTests
{
    internal const string DatabaseName="RAC_STAGE07_V2_RESEARCH_E98EC1C8E786";
    private const string MatrixHash="E98EC1C8E7861EE3C0D2C0E63353F3CA5622DE4D9EE12F3307F213BDFAADBFAF";
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [RacStage07V2FreezeFact]
    public async Task PreserveExactlyTheEligiblePairBeforeIndependentWindow()
    {
        Assert.True(OperatingSystem.IsWindows());
        Assert.True(IndependentResearchWindow.V2.CanFreeze(DateTimeOffset.UtcNow));
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var token=timeout.Token;
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RAC-Viso-Audit");
        var originalBytes=await File.ReadAllBytesAsync(Path.Combine(folder,"stage07-real-matrix-"+MatrixHash+".json"),token);
        Assert.Equal(MatrixHash,Convert.ToHexString(SHA256.HashData(originalBytes)));
        var original=System.Text.Encoding.UTF8.GetString(originalBytes);
        using var originalDoc=JsonDocument.Parse(original);
        var originalRows=originalDoc.RootElement.GetProperty("Rows").Deserialize<GabrielExperimentMatrix.Row[]>()!;
        var symbols=originalRows.Select(x=>x.Symbol).Distinct().ToArray();
        Assert.Equal(20,symbols.Length);
        var assessed=GabrielExperimentMatrix.Read(original,symbols);
        var selected=Assert.Single(GabrielStrategyRanking.FreezeCandidates(assessed));
        var expected=GabrielStrategyRanking.FreezePairs(assessed);
        Assert.Equal(2,expected.Count);
        Console.WriteLine("V2_EXPLORATORY_ELIGIBLE=1; INDEPENDENT_VALIDATION=false; DURABLE_LAB="+DatabaseName);
        var options=new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database="+DatabaseName+";Integrated Security=True;Encrypt=True;TrustServerCertificate=True")
            .Options;
        var factory=new Factory(options);
        await using(var db=new RacDbContext(options))
        {
            if(!await db.Database.CanConnectAsync(token)) await db.Database.MigrateAsync(token);
            else Assert.Empty(await db.Database.GetPendingMigrationsAsync(token));
            Assert.False(await db.PaperAccounts.AnyAsync(token));
            Assert.False(await db.TestnetOrders.AnyAsync(token));
            Assert.False(await db.IndependentResearchEvidence.AnyAsync(token));
        }
        using var http=RacResearchHttpTransport.CreateClient();
        var source=new GabrielDynamicHistoricalSource(new GabrielPublicArchiveClient(http),
            new ResearchQuantitativeExecutionStore(factory),new ResearchExecutionManifestStore(factory));
        var regenerated=await source.ReadAsync([selected.Symbol],token);
        using var replay=JsonDocument.Parse(regenerated);
        var replayRows=replay.RootElement.GetProperty("Rows").Deserialize<GabrielExperimentMatrix.Row[]>()!;
        Assert.Equal(144,replayRows.Length);
        Assert.Equal(originalRows.Where(x=>x.Symbol==selected.Symbol).ToArray(),replayRows);
        var regeneratedPairs=GabrielStrategyRanking.FreezePairs(GabrielExperimentMatrix.Read(regenerated,[selected.Symbol]));
        Assert.Equal(expected.Select(ResearchExperimentIdentity.Create).OrderBy(x=>x),
            regeneratedPairs.Select(ResearchExperimentIdentity.Create).OrderBy(x=>x));
        await using(var db=new RacDbContext(options))
        {
            var manifest=Assert.Single(await db.ResearchExecutionManifests.AsNoTracking().ToListAsync(token));
            Assert.Equal(144,manifest.Executions);
            var freeze=new IndependentResearchFreezeStore(factory,TimeProvider.System,IndependentResearchWindow.V2);
            var ids=await freeze.SavePairAsync(selected,manifest.ManifestId,token);
            Assert.Equal(2,ids.Count);
            Assert.Equal(ids,await freeze.AuditPairAsync(selected,manifest.ManifestId,token));
            var persisted=await db.IndependentResearchFreezes.AsNoTracking().OrderBy(x=>x.FreezeId).ToListAsync(token);
            Assert.Equal(2,persisted.Count);
            Assert.All(persisted,x=>Assert.Equal("V2",x.WindowVersion));
            Assert.All(persisted,x=>Assert.True(IndependentResearchWindow.V2.CanFreeze(x.FrozenUtc)));
            Assert.Equal(ids.OrderBy(x=>x),persisted.Select(x=>x.FreezeId).OrderBy(x=>x));
            var executions=await db.ResearchQuantitativeExecutions.AsNoTracking().OrderBy(x=>x.ExecutionId).ToListAsync(token);
            Assert.Equal(144,executions.Count);
            Assert.False(await db.IndependentResearchEvidence.AnyAsync(token));
            Assert.False(await db.TestnetOrders.AnyAsync(token));
            var proof=new {Scope="RESEARCH_ONLY",TradingAuthorized=false,IndependentValidation=false,
                Database=DatabaseName,OriginalMatrixSha256=MatrixHash,Window=IndependentResearchWindow.V2,
                Manifest=manifest,Freezes=persisted,HistoricalExecutions=executions};
            var bytes=JsonSerializer.SerializeToUtf8Bytes(proof,new JsonSerializerOptions{WriteIndented=true});
            var path=Path.Combine(folder,"stage07-v2-freeze-"+manifest.ManifestId+".json");
            if(File.Exists(path))
                Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)),Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path,token))));
            else
            {
                await using var fs=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                await fs.WriteAsync(bytes,token);
            }
            Console.WriteLine($"STAGE07_V2_FROZEN PAIR_CONFIGURATIONS=2 HISTORICAL_EXECUTIONS=144 MANIFEST={manifest.ManifestId} PROOF_SHA256={Convert.ToHexString(SHA256.HashData(bytes))} FROZEN_UTC={persisted[0].FrozenUtc:O} INDEPENDENT_VALIDATION=false");
        }
        // Deliberately retain the dedicated database for Jan-Jun 2027 research.
    }
}

public sealed class RacStage07V2CollectFactAttribute : FactAttribute
{
    public RacStage07V2CollectFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_STAGE07_V2_COLLECT")!="1")
            Skip="Explicit read/public-archive research collection opt-in required.";
    }
}

public sealed class RacStage07V2CollectLiveTests
{
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {
        public RacDbContext CreateDbContext()=>new(options);
    }

    [RacStage07V2CollectFact]
    public async Task CollectOnlyCompletedIndependentMonthsAndReviewWithoutTrading()
    {
        Assert.True(OperatingSystem.IsWindows());
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(12));
        var ct=deadline.Token;
        var window=IndependentResearchWindow.V2;
        var clock=TimeProvider.System;
        var options=new DbContextOptionsBuilder<RacDbContext>()
            .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database="+RacStage07V2FreezeLiveTests.DatabaseName+
                ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        var factory=new Factory(options);
        await using(var db=new RacDbContext(options))
        {
            Assert.True(await db.Database.CanConnectAsync(ct),"Dedicated frozen research database must already exist.");
            Assert.Empty(await db.Database.GetPendingMigrationsAsync(ct));
            Assert.False(await db.PaperAccounts.AnyAsync(ct));
            Assert.False(await db.TestnetOrders.AnyAsync(ct));
            Assert.Equal(2,await db.IndependentResearchFreezes.CountAsync(x=>x.WindowVersion=="V2",ct));
        }
        var freezes=new IndependentResearchFreezeStore(factory,clock,window);
        using var http=RacResearchHttpTransport.CreateClient();
        var evidence=new IndependentResearchEvidenceStore(factory,freezes,clock);
        var collector=new IndependentResearchCollector(factory,freezes,evidence,new GabrielPublicArchiveClient(http),clock);
        var saved=await collector.CollectAsync(ct);
        await using var check=new RacDbContext(options);
        var frozen=await check.IndependentResearchFreezes.AsNoTracking().Where(x=>x.WindowVersion=="V2").ToListAsync(ct);
        var stress=Assert.Single(frozen,x=>JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(x.ParametersJson)!.SlippagePctPerSide==.20m);
        var row=new ResearchExperimentPlan.Row(stress.Symbol,JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(stress.ParametersJson)!);
        var review=await new IndependentResearchReviewReader(factory,freezes,clock).ReadAsync(row,stress.ManifestId,ct);
        var entries=await check.IndependentResearchEvidence.AsNoTracking().ToListAsync(ct);
        var today=DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        Assert.All(entries,x=>Assert.True(window.ContainsMonth(x.Month) && x.Month.AddMonths(1)<=today));
        Assert.False(review.TradingAuthorized);
        Assert.False(await check.TestnetOrders.AnyAsync(ct));
        Assert.False(await check.PaperAccounts.AnyAsync(ct));
        if(!window.IsComplete(clock.GetUtcNow())) Assert.Equal("VALIDATION_PENDING",review.Classification.Status);
        Console.WriteLine($"STAGE07_V2_COLLECTION SAVED={saved} EVIDENCE={entries.Count}/12 CLASSIFICATION={review.Classification.Status} REASONS={string.Join(",",review.Classification.Reasons)} TRADING=false");
    }
}
