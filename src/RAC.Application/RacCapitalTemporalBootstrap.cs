using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Bounded, synthetic-only moving-block bootstrap of a normalized index (100).
/// The sample is caller-declared, not authenticated. Counts describe these
/// simulated paths, not calibrated forecasts or real-world risk/profitability.
/// No capital, orders, portfolio recommendations, or changes to risk controls.
/// </summary>
public static class RacCapitalTemporalBootstrap
{
    public sealed record Observation(DateOnly Month, DateTimeOffset AvailableUtc, decimal GrossReturn);
    public sealed record Settings(int BlockLength, int HorizonMonths, int PathCount, uint Seed,
        decimal BaseCostRate, decimal StressCostRate, decimal AdverseReturnHaircut, decimal FloorIndex);
    public sealed record Summary(decimal EndingP05, decimal EndingP50, decimal EndingP95,
        int FloorCrossingPaths, decimal WorstDrawdown);
    public sealed record Report(string Status, int PathCount, Summary Base, Summary Stress,
        int StressWorseEndingPaths, string DeclarationSha256, string DrawsSha256)
    {
        public bool TradingAuthorized => false;
        public bool TransferAuthorized => false;
        public bool RiskIncreaseAuthorized => false;
        public bool ReturnGuaranteed => false;
        public bool ProspectiveProbabilityVerified => false;
        public bool SourceAuthenticated => false;
    }

    public static Report Evaluate(bool syntheticOnly, DateTimeOffset cutoffUtc,
        IReadOnlyList<Observation> observations, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(settings);
        if (!syntheticOnly || !CanonicalUtc(cutoffUtc) || observations.Count is < 12 or > 120 ||
            settings.BlockLength < 2 || settings.BlockLength > 12 || settings.BlockLength > observations.Count ||
            settings.HorizonMonths is < 1 or > 60 || settings.PathCount is < 128 or > 2048 ||
            settings.BaseCostRate is < 0m or > .1m || settings.StressCostRate is < 0m or > .1m ||
            settings.StressCostRate < settings.BaseCostRate ||
            settings.AdverseReturnHaircut is < 0m or > 1m || settings.FloorIndex is <= 0m or >= 100m)
            throw new ArgumentException("Synthetic bootstrap scope or assumptions invalid.");

        // Validate the supplied order rather than sorting, imputing missing periods
        // or letting a future-published observation enter the synthetic cutoff.
        var series = new Observation[observations.Count];
        for (var i = 0; i < series.Length; i++)
        {
            var row = observations[i];
            if (row is null || row.Month.Day != 1 || row.Month >= new DateOnly(9999,12,1) ||
                !CanonicalUtc(row.AvailableUtc) || row.AvailableUtc > cutoffUtc ||
                row.AvailableUtc < new DateTimeOffset(row.Month.AddMonths(1).ToDateTime(TimeOnly.MinValue),TimeSpan.Zero) ||
                row.GrossReturn is < -1m or > 1m ||
                (i > 0 && row.Month != series[i-1].Month.AddMonths(1)))
                throw new ArgumentException("Invalid or unavailable synthetic observation.");
            series[i] = row;
        }

        var declaration = Declaration(cutoffUtc, series, settings);
        var drawBytes = new byte[settings.PathCount * settings.HorizonMonths * sizeof(int)];
        var cursor = 0;
        var random = new CounterDraws(settings.Seed);
        var baseEnding = new decimal[settings.PathCount];
        var stressEnding = new decimal[settings.PathCount];
        var baseCrossings = 0;
        var stressCrossings = 0;
        var worseEndings = 0;
        var baseWorst = 0m;
        var stressWorst = 0m;

        for (var path = 0; path < settings.PathCount; path++)
        {
            var basis = 100m;
            var stress = 100m;
            var basePeak = basis;
            var stressPeak = stress;
            var baseCrossed = false;
            var stressCrossed = false;

            for (var month = 0; month < settings.HorizonMonths;)
            {
                // Moving blocks preserve within-block chronological dependence;
                // no wrapping from the sample's final month to its first.
                var start = random.Next(series.Length - settings.BlockLength + 1);
                var length = Math.Min(settings.BlockLength, settings.HorizonMonths - month);
                for (var offset = 0; offset < length; offset++, month++)
                {
                    var index = start + offset;
                    BinaryPrimitives.WriteInt32LittleEndian(drawBytes.AsSpan(cursor,sizeof(int)),index);
                    cursor += sizeof(int);
                    var gross = series[index].GrossReturn;
                    var adverse = Math.Max(-1m,gross - settings.AdverseReturnHaircut);
                    // Paired paths share the exact same draws; both use a
                    // multiplicative post-return synthetic cost haircut.
                    basis *= (1m + gross) * (1m - settings.BaseCostRate);
                    stress *= (1m + adverse) * (1m - settings.StressCostRate);
                    basePeak = Math.Max(basePeak,basis);
                    stressPeak = Math.Max(stressPeak,stress);
                    baseWorst = Math.Max(baseWorst,1m-basis/basePeak);
                    stressWorst = Math.Max(stressWorst,1m-stress/stressPeak);
                    baseCrossed |= basis <= settings.FloorIndex;
                    stressCrossed |= stress <= settings.FloorIndex;
                }
            }

            baseEnding[path] = basis;
            stressEnding[path] = stress;
            if (baseCrossed) baseCrossings++;
            if (stressCrossed) stressCrossings++;
            if (stress < basis) worseEndings++;
        }

        return new("SYNTHETIC_MOVING_BLOCK_BOOTSTRAP_ONLY",settings.PathCount,
            Summarize(baseEnding,baseCrossings,baseWorst),Summarize(stressEnding,stressCrossings,stressWorst),
            worseEndings,declaration,Convert.ToHexString(SHA256.HashData(drawBytes)));
    }

    private static Summary Summarize(decimal[] endings,int crossings,decimal worstDrawdown)
    {
        Array.Sort(endings);
        // Nearest rank, without interpolation or a future probability claim.
        decimal Percentile(int percent) => endings[(endings.Length * percent + 99) / 100 - 1];
        return new(Percentile(5),Percentile(50),Percentile(95),crossings,worstDrawdown);
    }

    private static bool CanonicalUtc(DateTimeOffset value) => value != default && value.Offset == TimeSpan.Zero;

    private static string Declaration(DateTimeOffset cutoff, Observation[] series, Settings settings)
    {
        // Normalize decimal representations and dates; no ambient locale or
        // mutable input collection enters the versioned replay declaration.
        static string Number(decimal value) => value.ToString("G29",CultureInfo.InvariantCulture);
        static string Instant(DateTimeOffset value) => value.ToString("O",CultureInfo.InvariantCulture);
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_MOVING_BLOCK_BOOTSTRAP_V1",
            Scope = "SYNTHETIC_ONLY",
            CutoffUtc = Instant(cutoff),
            settings.BlockLength,settings.HorizonMonths,settings.PathCount,settings.Seed,
            BaseCostRate = Number(settings.BaseCostRate), StressCostRate = Number(settings.StressCostRate),
            AdverseReturnHaircut = Number(settings.AdverseReturnHaircut), FloorIndex = Number(settings.FloorIndex),
            Observations = series.Select(x => new
            {
                Month = x.Month.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
                AvailableUtc = Instant(x.AvailableUtc), GrossReturn = Number(x.GrossReturn)
            }).ToArray()
        })));
    }

    // Fixed V1 SHA-256 counter draws: little-endian uint seed + ulong counter.
    // Rejection sampling removes modulo bias. This is not a secret/random-key
    // generator and never uses ambient RNG or silently reseeds on replay.
    private sealed class CounterDraws(uint seed)
    {
        private ulong counter;
        public int Next(int exclusiveUpperBound)
        {
            var bound = (uint)exclusiveUpperBound;
            var threshold = (uint)((1UL << 32) % bound);
            Span<byte> input = stackalloc byte[sizeof(uint) + sizeof(ulong)];
            Span<byte> hash = stackalloc byte[32];
            BinaryPrimitives.WriteUInt32LittleEndian(input,seed);
            for (var attempt = 0; attempt < 32; attempt++)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(input[sizeof(uint)..],counter++);
                SHA256.HashData(input,hash);
                var draw = BinaryPrimitives.ReadUInt32LittleEndian(hash);
                if (draw >= threshold) return (int)(draw % bound);
            }
            throw new InvalidOperationException("Synthetic draw rejection budget exceeded.");
        }
    }
}
