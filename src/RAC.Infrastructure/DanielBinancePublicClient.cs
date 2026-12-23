using System.Diagnostics;
using RAC.Application;
namespace RAC.Infrastructure;

public sealed class DanielBinancePublicClient(HttpClient http)
{
    private readonly SemaphoreSlim gate = new(1,1);
    private DateTimeOffset nextAllowed = DateTimeOffset.MinValue;

    public async Task<IReadOnlyList<DanielMarketObservation>> ReadAsync(CancellationToken ct) => (await ReadCoverageAsync(ct)).Observations;

    public async Task<DanielMarketCoverage> ReadCoverageAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if(DateTimeOffset.UtcNow<nextAllowed) throw new InvalidOperationException("Market discovery cooldown.");
            nextAllowed=DateTimeOffset.UtcNow.AddMinutes(1);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var info=await GetAsync("exchangeInfo",timeout.Token);
            var tickerStarted=Stopwatch.GetTimestamp();
            TimeSpan? tickerDuration=null;
            try
            {
                var tickers=await GetAsync("ticker/24hr",timeout.Token);
                // Freeze the existing receive-time boundary before any listener
                // callback; duration covers the existing GET and decoding only.
                var receivedUtc=DateTimeOffset.UtcNow;
                tickerDuration=Stopwatch.GetElapsedTime(tickerStarted);
                var ages=new DanielTimestampAgeCounts();
                var coverage=DanielBinanceMarketParser.ParseCoverage(info,tickers,receivedUtc,ages);
                // No partial age counts from a malformed/incomplete parse.
                try { DanielMarketCoverageMetrics.RecordAges(ages); } catch { }
                return coverage;
            }
            finally
            {
                // Observation only. Neither a failing listener nor transport
                // failure must alter the existing control flow, gate or retry policy.
                try { DanielMarketCoverageMetrics.RecordTickerDuration(tickerDuration ?? Stopwatch.GetElapsedTime(tickerStarted),tickerDuration.HasValue); } catch { }
            }
        }
        finally { gate.Release(); }
    }

    private async Task<string> GetAsync(string path,CancellationToken ct)
    {
        using var response=await http.GetAsync("https://api.binance.com/api/v3/"+path,ct);
        if((int)response.StatusCode is 429 or 418)
        {
            var retry=response.Headers.RetryAfter;
            var until=retry?.Date ?? DateTimeOffset.UtcNow.Add(retry?.Delta ?? TimeSpan.FromMinutes(5));
            if(until>nextAllowed) nextAllowed=until;
        }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }
}
