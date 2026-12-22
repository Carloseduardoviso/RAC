using RAC.Application;
using RAC.Domain;
using static RAC.Application.PaperCaptureLineagePreflight;

namespace RAC.Tests;

public sealed class PaperCaptureLineagePreflightTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 22, 13, 0, 0, TimeSpan.Zero);
    private static readonly Guid Run = Guid.Parse("10e5350b-ec4a-46e8-97e6-61207fa54c7c");
    private static readonly string Artifact = new('A', 64);
    private static readonly string Risk = new('B', 64);
    private static readonly MarketCandlePoint Candle = new("BTCUSDT", Start.AddMinutes(-2), Start.AddMinutes(-1),
        10m, 11m, 9m, 10m, 1m, 10m, 1);
    private static readonly RawInput Input = new([Candle], "synthetic quote body");
    private static PaperAccount Account(DateTimeOffset updated, DateTimeOffset? cycle = null, bool locked = false) =>
        new() { Id = 1, Running = !locked, RiskLocked = locked, UpdatedUtc = updated,
            LastCycleUtc = cycle, CurrentDayUtc = new DateOnly(2026, 12, 22), NextContributionUtc = Start.AddDays(30) };

    // Declared in-memory sequence without trades, returns, approval or market connection.
    private static (Anchor Anchor, PaperExecutionCapture.Manifest Manifest, RawInput[] Inputs, PaperExecutionCapture.Proof[] Proofs)
        Fixture(RawInput? input = null, bool blocked = false, Guid? runId = null, DateTimeOffset? blockedCycle = null)
    {
        var actual = input ?? Input;
        var initial = new PaperExecutionCapture.Snapshot(Account(Start), [], [], [], [], 0, 0, false);
        var after = initial with { Account = Account(Start.AddSeconds(2), blocked ? blockedCycle : Start.AddSeconds(2), blocked) };
        var hash = PaperExecutionCapture.InputDigest(actual.Candles, actual.QuoteBody);
        var manifest = PaperExecutionCapture.Begin(runId ?? Run, "synthetic-evaluator", Artifact, Risk, Start, initial, [hash]);
        var frame = PaperExecutionCapture.Seal(manifest, null, 0, hash, initial, after, Start.AddSeconds(3));
        return (new(manifest.RunId, manifest.Sha256, frame.Sha256, manifest.EvaluatorVersion, Artifact, Risk),
            manifest, [actual], [new(frame, initial, after)]);
    }

    [Fact]
    public void ValidRawCaptureStillRequiresIndependentResearchReview()
    {
        var f = Fixture();
        var result = Evaluate(f.Anchor, f.Manifest, f.Inputs, f.Proofs, Start.AddSeconds(5));
        Assert.Equal("RESEARCH_APPROVAL_REQUIRED", result.Status);
        Assert.True(result.CaptureVerified);
        Assert.Equal(1, result.Cycles);
        Assert.False(result.Homologated);
        Assert.False(result.OrderPlacementEnabled);
        Assert.False(result.IndependentEvidenceAuthenticated);
        Assert.False(result.AnchorAuthenticated);
        Assert.False(result.ImplementationEquivalenceProven);
        Assert.Null(result.RunSha256);
    }

    [Fact]
    public void RejectsMismatchedCustodyAnchorsAndRawInputsEvenWhenSeparateCaptureIsConsistent()
    {
        var f = Fixture();
        var other = Fixture(runId: Guid.NewGuid());
        Assert.Equal("ANCHOR_MISMATCH", Evaluate(f.Anchor, other.Manifest, other.Inputs, other.Proofs, Start.AddSeconds(5)).Status);
        Assert.Equal("ANCHOR_MISMATCH", Evaluate(f.Anchor with { FinalFrameSha256 = new string('C', 64) },
            f.Manifest, f.Inputs, f.Proofs, Start.AddSeconds(5)).Status);
        Assert.Equal("ANCHOR_MISMATCH", Evaluate(f.Anchor with { RiskSha256 = new string('D', 64) },
            f.Manifest, f.Inputs, f.Proofs, Start.AddSeconds(5)).Status);
        var swapped = Evaluate(f.Anchor, f.Manifest, [Input with { QuoteBody = "different raw bytes" }],
            f.Proofs, Start.AddSeconds(5));
        Assert.Equal("RAW_INPUT_MISMATCH", swapped.Status);
        Assert.False(swapped.CaptureVerified);
        Assert.Equal("CAPTURE_INCOMPLETE", Evaluate(f.Anchor, f.Manifest, [], f.Proofs, Start.AddSeconds(5)).Status);
        Assert.Equal("CAPTURE_INCOMPLETE", Evaluate(f.Anchor, f.Manifest, f.Inputs, [], Start.AddSeconds(5)).Status);
        f.Proofs[0].After.Account.CashBrl += 1m;
        Assert.Equal("CAPTURE_INCONSISTENT", Evaluate(f.Anchor, f.Manifest, f.Inputs, f.Proofs, Start.AddSeconds(5)).Status);
    }

    [Fact]
    public void RejectsHashConsistentFutureCandlesAndMalformedUnicodeBeforeLegacyDigest()
    {
        var future = Fixture(Input with { Candles = [Candle with
        {
            OpenUtc = Start.AddSeconds(1), CloseUtc = Start.AddSeconds(3)
        }] });
        Assert.Equal("RAW_INPUT_INVALID", Evaluate(future.Anchor, future.Manifest, future.Inputs,
            future.Proofs, Start.AddSeconds(5)).Status);
        var encoded = Fixture(Input with { QuoteBody = "quote \uFFFD" });
        var invalid = Input with { QuoteBody = "quote \uD800" };
        // Legacy replacement encoding can collapse these into the same digest.
        Assert.Equal(PaperExecutionCapture.InputDigest(encoded.Inputs[0].Candles, encoded.Inputs[0].QuoteBody),
            PaperExecutionCapture.InputDigest(invalid.Candles, invalid.QuoteBody));
        Assert.Equal("RAW_INPUT_INVALID", Evaluate(encoded.Anchor, encoded.Manifest, [invalid],
            encoded.Proofs, Start.AddSeconds(5)).Status);
    }

    [Fact]
    public void RiskBlockAndFutureProofNeverAuthorizeLineage()
    {
        var blocked = Fixture(blocked: true);
        var result = Evaluate(blocked.Anchor, blocked.Manifest, blocked.Inputs, blocked.Proofs, Start.AddSeconds(5));
        Assert.Equal("CAPTURE_CONSISTENT_RISK_BLOCKED", result.Status);
        Assert.True(result.CaptureVerified);
        Assert.False(result.Homologated);
        var f = Fixture();
        Assert.Equal("CAPTURE_OUTSIDE_REVIEW_TIME", Evaluate(f.Anchor, f.Manifest, f.Inputs,
            f.Proofs, Start.AddSeconds(2)).Status);
        var unbound = Evaluate(f.Anchor, f.Manifest, f.Inputs, f.Proofs, Start.AddSeconds(5),
            references: [new PaperStrategyLineage.Reference(new string('D',64), "FILL", 1, new string('E',64))]);
        Assert.Equal("RESEARCH_APPROVAL_REQUIRED", unbound.Status);
        Assert.Null(unbound.RunSha256);
    }

    [Fact]
    public void BlockedFrameWithFuturePersistedCycleAndIncompleteReviewBothFailClosed()
    {
        var invalid = Fixture(blocked: true, blockedCycle: Start.AddMinutes(10));
        Assert.Equal("CAPTURE_INCONSISTENT", Evaluate(invalid.Anchor, invalid.Manifest, invalid.Inputs,
            invalid.Proofs, Start.AddSeconds(5)).Status);

        var f = Fixture();
        // Deliberately incomplete research bundle, not an approval receipt.
        var incomplete = new PaperStrategyLineage.ResearchReview(null!, "", Start, Start,
            IndependentResearchWindow.V2, "", [], null!);
        var result = Evaluate(f.Anchor, f.Manifest, f.Inputs, f.Proofs, Start.AddSeconds(5), incomplete);
        Assert.Equal("REVIEW_NOT_ELIGIBLE", result.Status);
        Assert.True(result.CaptureVerified);
        Assert.False(result.Homologated);
        Assert.Null(result.RunSha256);
    }
}
