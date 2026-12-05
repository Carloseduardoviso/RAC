namespace RAC.Application;

// Read-only assessment; never grants approval or changes the account.
public static class PaperRecoveryRiskAssessment
{
    public sealed record Result(decimal MarkBrl, decimal EquityBrl, bool StopBreached, string? RiskReason);
    public static Result Assess(decimal cash, decimal quantity, decimal stop,
        decimal quote, decimal rate, decimal dayStart, decimal peak,
        DateTimeOffset observed, DateTimeOffset now)
    {
        if (cash < 0 || quantity <= 0 || stop <= 0 || quote <= 0 || rate <= 0 ||
            dayStart <= 0 || peak <= 0 || observed > now ||
            now - observed > TimeSpan.FromSeconds(30))
            throw new InvalidOperationException("Invalid or stale recovery evidence.");
        var mark = quote * rate;
        var equity = cash + quantity * mark;
        return new(mark, equity, mark <= stop, PaperRisk.LockReason(equity, dayStart, peak));
    }
}
