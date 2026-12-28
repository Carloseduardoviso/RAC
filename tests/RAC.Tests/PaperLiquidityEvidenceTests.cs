using RAC.Application;

namespace RAC.Tests;

public sealed class PaperLiquidityEvidenceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(100)]
    public void Candle_proxy_never_claims_executable_depth(int volume)
    {
        var quote = PaperLiquidityStressAudit.Assess(100m, 101m, 99m,
            volume, volume * 100m, 100m, 0.01m, 1m);
        Assert.Equal("AGGREGATED_CANDLE_PROXY", quote.InputBasis);
        Assert.False(quote.ExecutableDepthVerified);
        Assert.False(quote.OrderPlacementEnabled);
        Assert.False(quote.PromotionAllowed);
        Assert.False(quote.PaperModified);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(20, true)]
    [InlineData(100, true)]
    public void Cost_availability_distinguishes_no_fill_from_estimate(int volume, bool available)
    {
        var quote = PaperLiquidityStressAudit.Assess(100m, 100m, 100m,
            volume, volume * 100m, 100m, 0.01m, 1m);
        Assert.Equal(available, quote.CostEstimateAvailable);
        Assert.Equal(available, quote.FilledNotional > 0m);
    }
}