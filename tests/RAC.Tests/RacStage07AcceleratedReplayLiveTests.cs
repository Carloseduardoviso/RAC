using RAC.Application;
using RAC.Infrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacStage07AcceleratedFactAttribute : FactAttribute
{
    public RacStage07AcceleratedFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RAC_STAGE07_ACCELERATED") != "1")
            Skip = "Explicit public retrospective replay opt-in required.";
    }
}

// Test-only retrospective challenge. Never writes to the prospective database,
// changes the system clock, creates an independent freeze, or authorizes trading.
public sealed class RacStage07AcceleratedReplayLiveTests
{
    private const string MatrixHash = "E98EC1C8E7861EE3C0D2C0E63353F3CA5622DE4D9EE12F3307F213BDFAADBFAF";
    [RacStage07AcceleratedFact]
    public async Task ReplaySixClosedUnselectedHistoricalMonthsAndExerciseV2Clock()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var ct = deadline.Token;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RAC-Viso-Audit");
        var original = await File.ReadAllBytesAsync(Path.Combine(folder, "stage07-real-matrix-" + MatrixHash + ".json"), ct);
        Assert.Equal(MatrixHash, Convert.ToHexString(SHA256.HashData(original)));
        using var matrix = JsonDocument.Parse(original);
        var symbols = matrix.RootElement.GetProperty("Rows").Deserialize<GabrielExperimentMatrix.Row[]>()!.Select(x => x.Symbol).Distinct().ToArray();
        var pair = GabrielStrategyRanking.FreezePairs(GabrielExperimentMatrix.Read(Encoding.UTF8.GetString(original), symbols));
        Assert.Equal(2, pair.Count);
        var symbol = Assert.Single(pair.Select(x => x.Symbol).Distinct());
        var start = new DateOnly(2025, 11, 1);
        var window = IndependentResearchWindow.V2;
        var rows = new List<IndependentResearchGate.Evidence>();
        var provenance = new List<object>();
        using var http = RacResearchHttpTransport.CreateClient();
        for (var i = 0; i < 6; i++)
        {
            var actualMonth = start.AddMonths(i);
            Assert.True(actualMonth < new DateOnly(2026,5,1));
            var name = $"{symbol}-1m-{actualMonth:yyyy-MM}.zip";
            var url = $"https://data.binance.vision/data/spot/monthly/klines/{symbol}/1m/{name}";
            var checksum = Encoding.ASCII.GetString(await Download(http, url + ".CHECKSUM", 1024, ct))
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, checksum.Length);
            Assert.Equal(name, checksum[1]);
            Assert.True(checksum[0].Length == 64 && checksum[0].All(Uri.IsHexDigit));
            var zip = await Download(http, url, MonthlyArchiveResearch.MaximumCompressedBytes, ct);
            var digest = Convert.ToHexString(SHA256.HashData(zip));
            Assert.Equal(checksum[0].ToUpperInvariant(), digest);
            var data = GabrielHistoricalArchiveReader.Read(symbol, actualMonth.Year, actualMonth.Month, zip, digest);
            Assert.Equal(DateTime.DaysInMonth(actualMonth.Year, actualMonth.Month) * 1440, data.Count);
            foreach (var row in pair)
            {
                var result = ResearchExperimentReplay.RunDetailed(data, row.Parameters, ct:ct);
                // Virtual month is for the classifier test only. ActualMonth is
                // retained separately; never pass these rows to any evidence store.
                var evidence = new IndependentResearchGate.Evidence(window.Start.AddMonths(i),
                    (row.Parameters.FeePctPerSide + row.Parameters.SlippagePctPerSide)/100,
                    result.Summary.Trades, result.RealizedProfit, result.RealizedLoss,
                    result.Summary.DrawdownPct, result.Summary.Unresolved);
                rows.Add(evidence);
                provenance.Add(new { ActualMonth = actualMonth, ArchiveSha256 = digest, VirtualMonth = evidence.Month,
                    Parameters = row.Parameters, result.Summary, result.RealizedProfit, result.RealizedLoss });
            }
            Console.WriteLine($"RETROSPECTIVE_ARCHIVE {i+1}/6 ACTUAL_MONTH={actualMonth:yyyy-MM} CANDLES={data.Count} SHA256={digest}");
        }
        Assert.Equal(12, rows.Count);
        var virtualEnd = new DateTimeOffset(window.End.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        Assert.Equal("VALIDATION_PENDING", IndependentResearchClassification.Evaluate(rows, virtualEnd.AddSeconds(-1), window).Status);
        Assert.Equal("VALIDATION_PENDING", IndependentResearchClassification.Evaluate(rows.Take(11).ToArray(), virtualEnd, window).Status);
        var simulated = IndependentResearchClassification.Evaluate(rows, virtualEnd, window);
        Assert.Contains(simulated.Status, new[] { "RESEARCH_REJECTED", "HUMAN_REVIEW_REQUIRED" });
        Assert.False(simulated.TradingAuthorized);
        var summary = rows.GroupBy(x => x.Cost).Select(g => new { Cost = g.Key, Trades = g.Sum(x=>x.Trades),
            PositiveMonths = g.Count(x=>x.Profit>x.Loss), Profit = g.Sum(x=>x.Profit), Loss = g.Sum(x=>x.Loss),
            ProfitFactor = g.Sum(x=>x.Loss)>0 ? g.Sum(x=>x.Profit)/g.Sum(x=>x.Loss) : (decimal?)null,
            MaxDrawdownPct = g.Max(x=>x.DrawdownPct), UnresolvedMonths = g.Count(x=>x.Unresolved) }).ToArray();
        var proof = JsonSerializer.SerializeToUtf8Bytes(new { Scope="RETROSPECTIVE_LAB_ONLY", TradingAuthorized=false,
            IndependentValidation=false, MatrixHash, ActualStart=start, ActualEnd=start.AddMonths(6),
            SimulatedWindow=window, VirtualAsOf=virtualEnd, ObservedUtc=DateTimeOffset.UtcNow,
            SimulatedClassification=simulated, Summary=summary, Provenance=provenance }, new JsonSerializerOptions { WriteIndented=true });
        var proofHash = Convert.ToHexString(SHA256.HashData(proof));
        var proofPath = Path.Combine(folder, "stage07-retrospective-" + proofHash + ".json");
        await using(var output = new FileStream(proofPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await output.WriteAsync(proof,ct);
        Console.WriteLine($"STAGE07_RETROSPECTIVE 6_ARCHIVES 12_REPLAYS SIMULATED_CLASS={simulated.Status} REASONS={string.Join(",",simulated.Reasons)} REAL_INDEPENDENT_VALIDATION=false TRADING=false SHA256={proofHash}");
        Console.WriteLine("RETROSPECTIVE_SUMMARY "+JsonSerializer.Serialize(summary));
    }

    private static async Task<byte[]> Download(HttpClient http, string url, int maximum, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength>maximum) throw new InvalidDataException("Public archive exceeds bound.");
        await using var source=await response.Content.ReadAsStreamAsync(ct);
        using var output=new MemoryStream();
        var buffer=new byte[8192];
        int read;
        while((read=await source.ReadAsync(buffer.AsMemory(),ct))!=0)
        {
            if(output.Length+read>maximum) throw new InvalidDataException("Public archive exceeds bound.");
            output.Write(buffer,0,read);
        }
        if(output.Length==0) throw new InvalidDataException("Empty public archive.");
        return output.ToArray();
    }
}
