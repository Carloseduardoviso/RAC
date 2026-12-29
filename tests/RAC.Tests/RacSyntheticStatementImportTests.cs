using RAC.Application;
namespace RAC.Tests;
public sealed class RacSyntheticStatementImportTests
{
    private const string Header = "source,account,currency,start,end,opening,closing,count";
    private const string MovementHeader = "line,booked,kind,amount";
    private const string Balance = "SYNTH_SOURCE,SYNTH_ACCOUNT,BRL,2026-01-01,2026-02-01,1000,1300,2";
    private const string Lines = "SYNTH_1,2026-01-05,Contribution,500\nSYNTH_2,2026-01-08,Expense,200";
    private static string Sample(string? balance = null, string? lines = null) =>
        $"{Header}\n{balance ?? Balance}\n{MovementHeader}\n{lines ?? Lines}";
    [Fact]
    public void Declared_fixture_reconciles_without_authorization()
    {
        var report = RacSyntheticStatementImport.Evaluate(Sample());
        Assert.True(report.Reconciled);
        Assert.Equal(1300, Assert.Single(report.Accounts).ExpectedClosingMinorUnits);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.TransferAuthorized);
        Assert.False(report.CustodyVerified);
    }
    [Fact]
    public void Declared_balance_discrepancy_remains_visible()
    {
        var report = RacSyntheticStatementImport.Evaluate(Sample(Balance.Replace("1300", "1400")));
        Assert.False(report.Reconciled);
        Assert.Contains("CLOSING_BALANCE_MISMATCH", Assert.Single(report.Accounts).Findings);
    }
    [Theory]
    [InlineData("SYNTH_1,2026-01-05,Contribution,500\nSYNTH_1,2026-01-08,Expense,200")]
    [InlineData("SYNTH_1,2026-02-01,Contribution,500")]
    [InlineData("SYNTH_1,2026-01-05,Contribution,-500")]
    [InlineData("SYNTH_1,2026-01-05,Unknown,500")]
    public void Invalid_or_duplicate_fixture_rows_are_rejected(string rows) =>
        Assert.Throws<ArgumentException>(() => RacSyntheticStatementImport.Evaluate(Sample(lines: rows)));
    [Fact]
    public void Rejects_nonfictional_source() =>
        Assert.Throws<ArgumentException>(() => RacSyntheticStatementImport.Evaluate(Sample(Balance.Replace("SYNTH_SOURCE", "BANK"))));
    [Fact]
    public void Rejects_oversized_input() =>
        Assert.Throws<ArgumentException>(() => RacSyntheticStatementImport.Evaluate(new string('a', 262145)));
}