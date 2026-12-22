using RAC.Domain;
namespace RAC.Infrastructure;

// The organization registry stores base assets (BTC), whereas the PAPER ledger
// stores Spot symbols (BTCUSDT). Unknown/ambiguous mappings must fail closed.
internal static class RacOrganizationPaperAsset
{
    internal static string? Resolve(string? asset)
    {
        if(string.IsNullOrEmpty(asset))return null;
        if(RacMarketSymbols.Supported.Contains(asset,StringComparer.Ordinal))return asset;
        var symbol=asset+"USDT";
        return RacMarketSymbols.Supported.Contains(symbol,StringComparer.Ordinal)?symbol:null;
    }
}
