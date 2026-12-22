using RAC.Domain;

namespace RAC.Application;

/// <summary>Virtual exit accounting only. No broker, credentials, or order submission.
/// A net profit target is optional and must be explicitly configured; it is not a strategy recommendation.</summary>
public static class PaperProfitRealizationPolicy
{
    public const string ProfitTargetReason = "PAPER_PROFIT_TARGET";

    public sealed record Exit(string Reason, decimal PriceBrl, decimal FeeBrl,
        decimal NetCashBrl, decimal RealizedPnlBrl, decimal NetReturnPct);

    public static decimal? ValidateTarget(decimal? minimumNetProfitPct)
    {
        if (minimumNetProfitPct is <= 0m)
            throw new ArgumentOutOfRangeException(nameof(minimumNetProfitPct));
        return minimumNetProfitPct;
    }

    public static void EnsurePaperOnly(decimal? minimumNetProfitPct, bool testnetSubmissionAllowed,
        bool testnetEnabled)
    {
        ValidateTarget(minimumNetProfitPct);
        if (minimumNetProfitPct.HasValue && (testnetSubmissionAllowed || testnetEnabled))
            throw new InvalidOperationException("The optional profit target is PAPER-only.");
    }

    public static Exit? Evaluate(PaperPosition position, string signalAction,
        decimal? minimumNetProfitPct = null)
    {
        ArgumentNullException.ThrowIfNull(position);
        ValidateTarget(minimumNetProfitPct);
        if (position.Quantity <= 0m || position.EntryPriceBrl <= 0m ||
            position.LastPriceBrl <= 0m || position.EntryFeeBrl < 0m || position.StopPriceBrl < 0m)
            throw new InvalidOperationException("Invalid virtual position for exit accounting.");

        // Preserve the existing risk-stop and observational-exit precedence.
        var reason = position.LastPriceBrl <= position.StopPriceBrl ? "ATR_STOP" :
            signalAction == "SAIDA_OBSERVACIONAL" ? "SIGNAL_EXIT" : null;
        if (reason is null && minimumNetProfitPct is null)
            return null;

        var price = position.LastPriceBrl * (1m - PaperRisk.SlippagePercentPerSide / 100m);
        var gross = position.Quantity * price;
        var fee = gross * PaperRisk.FeePercentPerSide / 100m;
        var received = gross - fee;
        var costBasis = position.Quantity * position.EntryPriceBrl + position.EntryFeeBrl;
        var realized = received - costBasis;
        var netReturn = realized / costBasis * 100m;
        if (reason is null)
        {
            if (realized <= 0m || netReturn < minimumNetProfitPct!.Value)
                return null;
            reason = ProfitTargetReason;
        }
        return new Exit(reason, price, fee, received, realized, netReturn);
    }
}