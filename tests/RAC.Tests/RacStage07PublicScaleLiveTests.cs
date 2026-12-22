using RAC.Application;
using RAC.Infrastructure;
using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;

namespace RAC.Tests;

// Explicitly opted-in, anonymous public archive verification. No SQL, account,
// order, runtime activation or independent-validation claim.
public sealed class RacStage07PublicScaleFactAttribute : FactAttribute
{
    public RacStage07PublicScaleFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RAC_STAGE07_PUBLIC_SCALE") != "1")
            Skip = "Public archive scale verification requires explicit opt-in.";
    }
}

public sealed class RacStage07PublicScaleLiveTests
{
    [RacStage07PublicScaleFact]
    public async Task TwentyRealHistoricalAssetsProduceCompleteResearchOnlyMatrix()
    {
        string[] symbols = ["BTCUSDT","ETHUSDT","SOLUSDT","BNBUSDT","XRPUSDT","ADAUSDT",
            "DOGEUSDT","LINKUSDT","AVAXUSDT","LTCUSDT","DOTUSDT","TRXUSDT",
            "ATOMUSDT","NEARUSDT","UNIUSDT","AAVEUSDT","BCHUSDT","ETCUSDT","FILUSDT","XLMUSDT"];
        using var http = RacResearchHttpTransport.CreateClient();
        var archives = new GabrielPublicArchiveClient(http);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        var observed = new HashSet<(string,int)>();
        var evidence = new List<string>();
        var watch = Stopwatch.StartNew();
        var json = await GabrielHistoricalMatrixBuilder.BuildAsync(symbols, async (symbol,year,month,ct) =>
        {
            var archive = await archives.ReadAsync(symbol,year,month,ct);
            Assert.True(observed.Add((symbol,month)));
            evidence.Add($"{symbol}:{year:D4}-{month:D2}:{archive.Sha256}");
            Console.WriteLine($"ARCHIVE_VALIDATED {observed.Count}/120 {symbol} {year:D4}-{month:D2}");
            return archive;
        },deadline.Token);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(120,observed.Count);
        Assert.Equal(2880,document.RootElement.GetProperty("Rows").GetArrayLength());
        Assert.False(document.RootElement.GetProperty("TradingAuthorized").GetBoolean());
        Assert.False(document.RootElement.GetProperty("IndependentValidation").GetBoolean());
        var assessments=GabrielExperimentMatrix.Read(json,symbols);
        Assert.Equal(480,assessments.Count);
        var ranked=GabrielStrategyRanking.Rank(assessments);
        var eligible=GabrielStrategyRanking.FreezeCandidates(assessments);
        var pairs=GabrielStrategyRanking.FreezePairs(assessments);
        Assert.Equal(240,ranked.Count);
        Assert.Equal(2*eligible.Count,pairs.Count);
        Console.WriteLine($"STAGE07_EXPLORATORY_STRESS={ranked.Count} ELIGIBLE={eligible.Count} PAIR_CONFIGURATIONS={pairs.Count} INDEPENDENT_VALIDATION=false");
        foreach(var group in ranked.GroupBy(x=>x.Status).OrderBy(x=>x.Key,StringComparer.Ordinal))
            Console.WriteLine($"STAGE07_EXPLORATORY_STATUS={group.Key} COUNT={group.Count()}");
        var matrixHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        var evidenceHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",evidence))));
        // Preserve only public historical research evidence locally. Reuse never
        // stands in for an independent, prospective validation window.
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RAC-Viso-Audit");
        Directory.CreateDirectory(folder);
        var output=Path.Combine(folder,"stage07-real-matrix-"+matrixHash+".json");
        if(File.Exists(output))
            Assert.Equal(matrixHash,Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(output,deadline.Token))));
        else
        {
            await using var stream=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(json),deadline.Token);
        }
        Console.WriteLine($"STAGE07_MATRIX_LOCAL={Path.GetFileName(output)}");
        Console.WriteLine($"STAGE07_REAL_ARCHIVES=120 SYMBOLS=20 ROWS=2880 CONFIGURATIONS=480 SECONDS={watch.Elapsed.TotalSeconds:F2} MATRIX_SHA256={matrixHash} ARCHIVES_SHA256={evidenceHash}");
    }
}
