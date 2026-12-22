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
        Assert.Equal(480,GabrielExperimentMatrix.Read(json,symbols).Count);
        var matrixHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        var evidenceHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",evidence))));
        Console.WriteLine($"STAGE07_REAL_ARCHIVES=120 SYMBOLS=20 ROWS=2880 CONFIGURATIONS=480 SECONDS={watch.Elapsed.TotalSeconds:F2} MATRIX_SHA256={matrixHash} ARCHIVES_SHA256={evidenceHash}");
    }
}
