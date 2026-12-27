using RAC.Domain;

namespace RAC.Application;

/// <summary>Public USDT reference prices for PAPER research. Not executable quotations.</summary>
public sealed record BrokerPublicMarketSnapshot(string Provider, BrokerEnvironment Environment,
    DateTimeOffset ObservedUtc, IReadOnlyList<MarketPricePoint> Prices);

public sealed record BrokerAccountMarketSnapshot(BrokerAccountScope Account,
    DateTimeOffset ObservedUtc, IReadOnlyList<MarketPricePoint> Prices);

public sealed record BrokerPublicMarketCapability(string Provider, BrokerEnvironment Environment);

/// <summary>Only public quotes; deliberately exposes neither credentials nor order methods.</summary>
public interface IBrokerPublicMarketAdapter
{
    string Provider { get; }
    BrokerEnvironment Environment { get; }
    Task<BrokerPublicMarketSnapshot> ReadSnapshotAsync(CancellationToken ct);
}

/// <summary>Read-only routing without fallback between providers or environments.</summary>
public sealed class BrokerPublicMarketRegistry
{
    private readonly Dictionary<string, IBrokerPublicMarketAdapter> adapters = new(StringComparer.Ordinal);

    public BrokerPublicMarketRegistry(IEnumerable<IBrokerPublicMarketAdapter> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        foreach (var provider in providers)
        {
            if (provider is null || !BrokerAccountScope.IsProviderId(provider.Provider) ||
                provider.Environment != BrokerEnvironment.Paper || !adapters.TryAdd(provider.Provider, provider))
                throw new ArgumentException("Invalid or duplicate PAPER public market adapter.", nameof(providers));
        }
    }

    public IReadOnlyList<BrokerPublicMarketCapability> Available => adapters.Keys
        .Order(StringComparer.Ordinal)
        .Select(p => new BrokerPublicMarketCapability(p, BrokerEnvironment.Paper)).ToArray();

    public async Task<BrokerAccountMarketSnapshot> ReadAsync(BrokerAccountScope account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);
        ct.ThrowIfCancellationRequested();
        if (account.Environment != BrokerEnvironment.Paper ||
            !adapters.TryGetValue(account.Provider, out var adapter) ||
            adapter.Provider != account.Provider || adapter.Environment != account.Environment)
            throw new InvalidOperationException("No matching PAPER public market adapter.");
        var result = await adapter.ReadSnapshotAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (result is null || result.Provider != account.Provider || result.Environment != account.Environment ||
            adapter.Provider != account.Provider || adapter.Environment != account.Environment)
            throw new InvalidOperationException("Public market response identity mismatch.");
        if (result.ObservedUtc == default || result.Prices is null)
            throw new InvalidOperationException("Invalid public market snapshot.");

        // Bound untrusted adapter enumeration by the known PAPER reference universe.
        var maxPrices = RacMarketSymbols.Supported.Length;
        var expectedCount = result.Prices.Count;
        if (expectedCount <= 0 || expectedCount > maxPrices)
            throw new InvalidOperationException("Invalid public market price data.");
        var prices = result.Prices.Take(maxPrices + 1).ToArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (prices.Length != expectedCount || result.Prices.Count != expectedCount ||
            prices.Any(p => p is null || p.PriceUsdt <= 0 ||
            !RacMarketSymbols.IsSupported(p.Symbol) || !seen.Add(p.Symbol)))
            throw new InvalidOperationException("Invalid public market price data.");

        // Recheck cancellation and immutable route identity immediately before returning.
        ct.ThrowIfCancellationRequested();
        if (adapter.Provider != account.Provider || adapter.Environment != account.Environment)
            throw new InvalidOperationException("Public market response identity mismatch.");
        var publicationUtc = DateTimeOffset.UtcNow;
        // Match the existing three-minute cached public reference diagnostic.
        if (result.ObservedUtc > publicationUtc || publicationUtc - result.ObservedUtc > TimeSpan.FromMinutes(3))
            throw new InvalidOperationException("Invalid or stale public market snapshot.");
        return new BrokerAccountMarketSnapshot(account, result.ObservedUtc, Array.AsReadOnly(prices));
    }
}
