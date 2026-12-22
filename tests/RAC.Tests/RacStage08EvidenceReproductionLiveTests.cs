using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;
using RAC.Infrastructure;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacStage08ReproductionFactAttribute : FactAttribute
{
    public RacStage08ReproductionFactAttribute()
    {
        if(Environment.GetEnvironmentVariable("RAC_STAGE08_REPRODUCE")!="1")
            Skip="Explicit public archive and dedicated research database read-only audit opt-in required.";
    }
}

public sealed class RacStage08EvidenceReproductionLiveTests
{
    private const string ManifestId="E1C26702C73CFCDA562EC6F7D6D634D16229A797976FD1C78E741422D96C960E";
    private const string FreezeProof="9FED18EA844F93753A50BAE101F621FA238A7589F8FBF189ADBC67257B04CED5";

    [RacStage08ReproductionFact]
    public async Task ReproduceEveryFrozenHistoricalManifestExecutionFromPublicArchivesWithoutWriting()
    {
        Assert.True(OperatingSystem.IsWindows());
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var ct=deadline.Token;
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RAC-Viso-Audit");
        var bytes=await File.ReadAllBytesAsync(Path.Combine(folder,"stage07-v2-freeze-"+ManifestId+".json"),ct);
        Assert.Equal(FreezeProof,Convert.ToHexString(SHA256.HashData(bytes)));
        using var proof=JsonDocument.Parse(bytes);
        var proofRows=proof.RootElement.GetProperty("HistoricalExecutions").Deserialize<ResearchQuantitativeExecutionRecord[]>()!;
        Assert.Equal(144,proofRows.Length);
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database="+RacStage07V2FreezeLiveTests.DatabaseName+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        ResearchQuantitativeExecutionRecord[] records;
        ResearchExecutionManifestRecord manifest;
        int independentCount;
        await using(var db=new RacDbContext(options))
        {
            Assert.True(await db.Database.CanConnectAsync(ct));
            manifest=Assert.Single(await db.ResearchExecutionManifests.AsNoTracking().ToListAsync(ct));
            Assert.Equal(ManifestId,manifest.ManifestId);
            records=await db.ResearchQuantitativeExecutions.AsNoTracking().OrderBy(x=>x.ExecutionId).ToArrayAsync(ct);
            Assert.Equal(JsonSerializer.Serialize(proofRows),JsonSerializer.Serialize(records));
            Assert.Equal(144,records.Length);
            Assert.Equal(2,await db.IndependentResearchFreezes.CountAsync(ct));
            independentCount=await db.IndependentResearchEvidence.CountAsync(ct);
            Assert.False(await db.PaperAccounts.AnyAsync(ct));
            Assert.False(await db.TestnetOrders.AnyAsync(ct));
            Assert.False(db.ChangeTracker.HasChanges());
        }
        using var manifestJson=JsonDocument.Parse(manifest.EvidenceJson);
        Assert.Equal("RAC_MANIFEST_RESULTS_V2",manifestJson.RootElement.GetProperty("Schema").GetString());
        var hashes=manifestJson.RootElement.GetProperty("Results").EnumerateObject()
            .ToDictionary(x=>x.Name,x=>x.Value.GetString()!,StringComparer.Ordinal);
        Assert.Equal(144,hashes.Count);
        Assert.Equal(1,manifest.Assets);
        var symbol=Assert.Single(records.Select(x=>x.Symbol).Distinct());
        var catalog=ResearchExperimentCatalog.Create([symbol]);
        var plan=catalog.Entries.Select(x=>x.Row).ToHashSet();
        var evidence=new List<ResearchExecutionManifest.Evidence>();
        var confirmed=0;
        using var http=RacResearchHttpTransport.CreateClient();
        var client=new GabrielPublicArchiveClient(http);
        for(var month=5;month<=10;month++)
        {
            var date=new DateOnly(2026,month,1);
            var archive=await client.ReadAsync(symbol,2026,month,ct);
            var data=GabrielHistoricalArchiveReader.Read(symbol,2026,month,archive.Bytes,archive.Sha256);
            var group=records.Where(x=>x.Month==date).ToArray();
            Assert.Equal(24,group.Length);
            var actual= new HashSet<ResearchExperimentPlan.Row>();
            foreach(var record in group)
            {
                Assert.True(RacCollectiveQuantitativeResult.Verify(record));
                Assert.Equal(archive.Sha256.ToUpperInvariant(),record.SourceSha256);
                var row=new ResearchExperimentPlan.Row(record.Symbol,JsonSerializer.Deserialize<ResearchBacktestParameters.Experiment>(record.ParametersJson)!);
                Assert.True(actual.Add(row));
                Assert.Contains(row,plan);
                var result=ResearchExperimentReplay.Run(data,row.Parameters,ct:ct);
                Assert.Equal(JsonSerializer.Deserialize<ResearchExperimentReplay.Result>(record.ResultJson),result);
                Assert.Equal(hashes[record.ExecutionId],ResearchResultDigest.Create(record.ExecutionId,result));
                Assert.Equal(record.ExecutionId,ResearchExperimentExecutionIdentity.Create(row,archive.Sha256,date,manifest.EngineVersion));
                evidence.Add(new(row,date,archive.Sha256));
                confirmed++;
            }
            Assert.True(plan.SetEquals(actual));
            Console.WriteLine($"STAGE08_REPRODUCED MONTH={date:yyyy-MM} EXECUTIONS={confirmed}/144 SHA256={archive.Sha256}");
        }
        Assert.Equal(144,confirmed);
        Assert.Equal(manifest.ManifestId,ResearchExecutionManifest.Create([symbol],manifest.EngineVersion,evidence).Id);
        await using(var check=new RacDbContext(options))
        {
            Assert.Equal(JsonSerializer.Serialize(records),JsonSerializer.Serialize(await check.ResearchQuantitativeExecutions.AsNoTracking().OrderBy(x=>x.ExecutionId).ToArrayAsync(ct)));
            Assert.Equal(manifest.EvidenceJson,(await check.ResearchExecutionManifests.AsNoTracking().SingleAsync(ct)).EvidenceJson);
            Assert.Equal(2,await check.IndependentResearchFreezes.CountAsync(ct));
            Assert.Equal(independentCount,await check.IndependentResearchEvidence.CountAsync(ct));
            Assert.False(await check.PaperAccounts.AnyAsync(ct));
            Assert.False(await check.TestnetOrders.AnyAsync(ct));
            Assert.False(check.ChangeTracker.HasChanges());
        }
        Console.WriteLine($"STAGE08_EVIDENCE_REPRODUCTION_OK ARCHIVES=6 EXECUTIONS={confirmed} MANIFEST={manifest.ManifestId} INDEPENDENT_VALIDATION=false TRADING=false");
    }
}
