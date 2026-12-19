using RAC.Application;

namespace RAC.Tests;

public sealed class ProductionRiskExtremeValuesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly ProductionRiskLimits Limits = new(100m, 20m, 1m, 10m, 1, 3, 10,
        new HashSet<string>(StringComparer.Ordinal) { "BTCUSDT" });

    private static ProductionRiskSnapshot Safe() =>
        new(90m, 90m, 90m, 0m, 0, 0, 0, Now, Now, true, true, false, false, true);

    private static string? Check(ProductionRiskSnapshot snapshot) =>
        ProductionRiskGate.EvaluateReadiness(Limits, snapshot, "BTCUSDT", "BUY", 10m, Now);

    [Fact]
    public void ExtremeExposureCannotOverflowOrPassTheDiagnosticCap()
    {
        Assert.Equal("MAX_TOTAL_EXPOSURE", Check(Safe() with { OpenExposureUsdt = decimal.MaxValue }));
        Assert.Equal("MAX_TOTAL_EXPOSURE", Check(Safe() with { OpenExposureUsdt = 90.0001m }));
        Assert.Null(Check(Safe() with { OpenExposureUsdt = 90m }));
    }

    [Fact]
    public void TinyNonzeroBaselinesDoNotOverflowWhenEquityHasNotFallen()
    {
        const decimal tiny = 0.0000000000000000000000000001m;
        Assert.Null(Check(Safe() with { DailyStartingEquityUsdt = tiny, PeakEquityUsdt = tiny }));
        Assert.Equal("DAILY_LOSS_LOCK", Check(Safe() with { DailyStartingEquityUsdt = decimal.MaxValue }));
        Assert.Equal("DRAWDOWN_LOCK", Check(Safe() with { PeakEquityUsdt = decimal.MaxValue }));
    }

    [Fact]
    public void EmergencyAndSourceLevelBlockRemainIndependentOfExtremeInput()
    {
        var stopped = Safe() with { OpenExposureUsdt = decimal.MaxValue, EmergencyStopped = true };
        Assert.Equal("EMERGENCY_STOP", Check(stopped));
        Assert.Equal("REAL_TRADING_DISABLED_IN_SOURCE",
            ProductionRiskGate.Validate(Limits, stopped, "BTCUSDT", "BUY", 10m, Now));
        Assert.False(ProductionRiskGate.RealTradingImplementedAndAuthorized);
    }
}
