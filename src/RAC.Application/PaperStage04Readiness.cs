using RAC.Domain;

namespace RAC.Application;

/// <summary>Consultative stage-04 evidence only. No decision here promotes a strategy,
/// modifies PAPER, or authorizes a real or Testnet order.</summary>
public static class PaperStage04Readiness
{
    public static readonly TimeSpan ObservationWindow = TimeSpan.FromMinutes(30);
    public const int MaxObservationSamples = 120;

    public sealed record Result(string StrategyStatus, string ObservationStatus, string SustainedHomologationStatus,
        int ObservationSamples, string[] StrategyReasons, string[] ObservationReasons,
        bool Homologated, bool OrderPlacementEnabled);

    public static Result Evaluate(PaperLedgerAssessment.Result ledger,
        IReadOnlyList<PaperMonitorSample> samples, DateTimeOffset observedUtc,
        RacResearchPromotionGate.Decision? review = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(samples);
        var strategy = new List<string>();
        if (ledger.Status != "RECONCILED_CLOSED_TRADES" ||
            ledger.ClosedTrades <= 0 || ledger.RealizedNetPnlBrl is not > 0m)
            strategy.Add("NO_POSITIVE_RECONCILED_PAPER_EVIDENCE");
        if (review is null || review.Status != "RESEARCH_REVIEW_ONLY" ||
            !review.ResearchReviewEligible || review.TradingAuthorized ||
            review.Reasons.Length != 0)
            strategy.Add("VERIFIED_INDEPENDENT_RESEARCH_REVIEW_REQUIRED");
        var strategyStatus = strategy.Count == 0 ?
            "INDEPENDENT_HOMOLOGATION_PENDING" : "BLOCKED_NO_QUALIFIED_EVIDENCE";
        // Profit in an account does not identify the version or establish future returns.
        strategy.Add("STRATEGY_LEDGER_LINEAGE_AND_INDEPENDENT_HOMOLOGATION_REQUIRED");

        var issues = Observe(samples, observedUtc);
        var sustainedStatus = strategyStatus != "INDEPENDENT_HOMOLOGATION_PENDING"
            ? "BLOCKED_NO_QUALIFIED_STRATEGY"
            : issues.Length != 0 ? "BLOCKED_INSUFFICIENT_CONTINUITY" : "INDEPENDENT_SUSTAINED_REVIEW_PENDING";
        return new(strategyStatus, issues.Length == 0 ? "OBSERVED_LOCAL_CONTINUITY" :
            "INSUFFICIENT_OBSERVATION", sustainedStatus, samples.Count, strategy.ToArray(), issues, false, false);
    }

    private static string[] Observe(IReadOnlyList<PaperMonitorSample> input, DateTimeOffset now)
    {
        if (input.Count is < 29 or > MaxObservationSamples)
            return ["INSUFFICIENT_OR_TRUNCATED_MONITOR_SAMPLES"];
        var samples = input.OrderBy(s => s.RecordedUtc).ToArray();
        var start = now - ObservationWindow;
        if (samples[0].RecordedUtc > start.AddMinutes(2) ||
            samples[0].RecordedUtc < start || samples[^1].RecordedUtc > now ||
            now - samples[^1].RecordedUtc > TimeSpan.FromMinutes(2))
            return ["MONITOR_WINDOW_NOT_COVERED"];

        DateTimeOffset? lastSample = null, lastCycle = null;
        var cycles = new HashSet<DateTimeOffset>();
        foreach (var sample in samples)
        {
            if (lastSample is { } previous &&
                (sample.RecordedUtc <= previous ||
                 sample.RecordedUtc - previous > TimeSpan.FromMinutes(2)))
                return ["MONITORING_GAP_OR_DUPLICATE"];
            if (!sample.Running || sample.RiskLocked || sample.CashBrl < 0m ||
                sample.EquityBrl <= 0m || sample.DrawdownPercent < 0m ||
                sample.DrawdownPercent >= PaperRisk.MaxDrawdownPct ||
                sample.ReadyAgents != RacMarketSymbols.Supported.Length || sample.BlockedAgents != 0)
                return ["PAPER_NOT_HEALTHY_DURING_WINDOW"];
            if (sample.LastPaperCycleUtc is not { } cycle || cycle > sample.RecordedUtc ||
                sample.RecordedUtc - cycle > TimeSpan.FromMinutes(4) ||
                (lastCycle is { } priorCycle && cycle < priorCycle))
                return ["PAPER_CYCLE_NOT_CONTINUOUS"];
            cycles.Add(cycle);
            lastCycle = cycle;
            lastSample = sample.RecordedUtc;
        }
        if (cycles.Count < 2)
            return ["NO_CYCLE_PROGRESSION"];
        return [];
    }
}