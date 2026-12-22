using System.Text;
using System.Text.Json;
using RAC.Domain;

namespace RAC.Application;

/// <summary>
/// Joins two existing declared-evidence checks without accepting a second run
/// identity or an independently supplied result dataset. No custody authentication,
/// implementation equivalence, strategy approval, trading or operation is granted.
/// </summary>
public static class PaperCaptureLineagePreflight
{
    private const int MaxCycles = 120;
    private const int MaxDecisions = 20000;
    public sealed record Anchor(Guid RunId, string ManifestSha256, string FinalFrameSha256,
        string EvaluatorVersion, string ImplementationSha256, string RiskSha256);
    public sealed record RawInput(IReadOnlyList<MarketCandlePoint> Candles, string QuoteBody);
    public sealed record Result(string Status, bool CaptureVerified, int Cycles, string? RunSha256)
    {
        public bool Homologated => false;
        public bool OrderPlacementEnabled => false;
        public bool IndependentEvidenceAuthenticated => false;
        public bool AnchorAuthenticated => false;
        public bool ImplementationEquivalenceProven => false;
    }

    public static Result Evaluate(Anchor? anchor, PaperExecutionCapture.Manifest? manifest,
        IReadOnlyList<RawInput>? inputs, IReadOnlyList<PaperExecutionCapture.Proof>? proofs, DateTimeOffset now,
        PaperStrategyLineage.ResearchReview? research = null,
        IReadOnlyList<PaperStrategyLineage.Reference>? references = null)
    {
        static Result Block(string status) => new(status, false, 0, null);
        if (manifest is null || inputs is null || proofs is null || manifest.InputSha256 is null ||
            inputs.Count is < 1 or > MaxCycles || proofs.Count != inputs.Count || manifest.InputSha256.Count != inputs.Count)
            return Block("CAPTURE_INCOMPLETE");
        var declared = manifest with { InputSha256 = Array.AsReadOnly(manifest.InputSha256.ToArray()) };
        var bundle = proofs.ToArray();
        var raw = inputs.ToArray();
        if (bundle.Any(p => p is null || p.Frame is null || p.Before?.Account is null || p.After?.Account is null))
            return Block("CAPTURE_INCOMPLETE");
        if (anchor is null || anchor.RunId != declared.RunId || anchor.RunId == Guid.Empty ||
            !Digest(anchor.ManifestSha256) || !Digest(anchor.FinalFrameSha256) ||
            !Digest(anchor.ImplementationSha256) || !Digest(anchor.RiskSha256) ||
            anchor.ManifestSha256 != declared.Sha256 || anchor.FinalFrameSha256 != bundle[^1].Frame.Sha256 ||
            anchor.EvaluatorVersion != declared.EvaluatorVersion || anchor.ImplementationSha256 != declared.ImplementationSha256 ||
            anchor.RiskSha256 != declared.RiskSha256)
            return Block("ANCHOR_MISMATCH");
        if (now == default || declared.StartedUtc > now || bundle.Any(p => p.Frame.ObservedUtc > now))
            return Block("CAPTURE_OUTSIDE_REVIEW_TIME");

        var hashes = new string[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            var p = bundle[i];
            // On a persisted advancing cycle do not trust candles that only
            // closed after that cycle. For an actual stopped/locked transition,
            // no new cycle is required by the existing capture contract.
            var prior = p.Before.Account.LastCycleUtc;
            var cycle = p.After.Account.LastCycleUtc;
            // A risk-blocked state still cannot contain a cycle from the
            // future, nor erase/regress a previously persisted cycle.
            if (cycle is { } observedCycle && observedCycle > p.Frame.ObservedUtc ||
                prior is { } previousCycle && (cycle is null || cycle.Value < previousCycle))
                return Block("CAPTURE_INCONSISTENT");
            var cutoff = cycle is { } time && (prior is null || time > prior.Value)
                ? time : p.Frame.ObservedUtc;
            var input = raw[i];
            if (input?.Candles is null || input.Candles.Count is < 1 or > 3000 ||
                string.IsNullOrEmpty(input.QuoteBody))
                return Block("RAW_INPUT_INVALID");
            var candles = input.Candles.ToArray();
            if (candles.Any(c => !ValidCandle(c, cutoff)))
                return Block("RAW_INPUT_INVALID");
            try
            {
                // InputDigest uses UTF-8; reject malformed scalar sequences to
                // prevent replacement-character aliases before calling it.
                if (new UTF8Encoding(false, true).GetByteCount(input.QuoteBody) > 2_000_000)
                    return Block("RAW_INPUT_INVALID");
                hashes[i] = PaperExecutionCapture.InputDigest(candles, input.QuoteBody);
            }
            catch (ArgumentException) { return Block("RAW_INPUT_INVALID"); }
            if (hashes[i] != declared.InputSha256[i])
                return Block("RAW_INPUT_MISMATCH");
        }

        // Freeze a private copy of the terminal rows that will feed both the
        // verified capture and lineage gate. This is not durable atomic custody;
        // a corresponding capture-time authenticated store remains necessary.
        var final = bundle[^1].After;
        if (final.Fills is null || final.Positions is null || final.Monitors is null || final.Decisions is null ||
            final.Fills.Count > PaperLedgerAssessment.MaxFills || final.Positions.Count > RacMarketSymbols.Supported.Length ||
            final.Monitors.Count > PaperStage04Readiness.MaxObservationSamples || final.Decisions.Count > MaxDecisions)
            return Block("CAPTURE_INCONSISTENT");
        PaperExecutionCapture.Snapshot frozen;
        try
        {
            frozen = JsonSerializer.Deserialize<PaperExecutionCapture.Snapshot>(JsonSerializer.SerializeToUtf8Bytes(final))!;
            if (frozen is null) return Block("CAPTURE_INCONSISTENT");
        }
        catch (JsonException) { return Block("CAPTURE_INCONSISTENT"); }
        catch (InvalidOperationException) { return Block("CAPTURE_INCONSISTENT"); }
        bundle[^1] = bundle[^1] with { After = frozen };
        var captured = PaperExecutionCapture.Verify(declared, anchor.EvaluatorVersion, anchor.ImplementationSha256,
            anchor.RiskSha256, hashes, bundle);
        if (captured.Status == "CAPTURE_CONSISTENT_RISK_BLOCKED")
            return new(captured.Status, true, captured.Cycles, null);
        if (captured.Status != "CAPTURE_CONSISTENT_REVIEW_REQUIRED")
            return Block(captured.Status);

        if (research is null)
            return new("RESEARCH_APPROVAL_REQUIRED", true, captured.Cycles, null);

        // No run parameter or externally supplied fill/position/sample lists.
        // Existing lineage gate still enforces exact review and reference digests,
        // qualified research, realized ledger and independent PAPER continuity.
        var run = new PaperStrategyLineage.Run(declared.RunId, declared.EvaluatorVersion,
            declared.ImplementationSha256, declared.StartedUtc);
        var lineage = PaperStrategyLineage.Evaluate(research, run, frozen.Fills, frozen.Positions,
            frozen.Monitors, references, now);
        var status = lineage.Status == "DECLARED_LINEAGE_MATCHED_REVIEW_REQUIRED"
            ? "DECLARED_CAPTURE_AND_LINEAGE_REVIEW_REQUIRED" : lineage.Status;
        return new(status, true, captured.Cycles, lineage.RunSha256);
    }

    private static bool Digest(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static bool ValidCandle(MarketCandlePoint? c, DateTimeOffset cutoff) =>
        c is not null && RacMarketSymbols.IsSupported(c.Symbol) && c.OpenUtc != default &&
        c.OpenUtc < c.CloseUtc && c.CloseUtc <= cutoff &&
        c.Open > 0m && c.Close > 0m && c.Low > 0m && c.High >= Math.Max(c.Open, c.Close) &&
        c.Low <= Math.Min(c.Open, c.Close) && c.Volume >= 0m && c.QuoteVolume >= 0m && c.Trades >= 0;
}
