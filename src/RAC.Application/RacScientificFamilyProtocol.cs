using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Preregistered family screen for existing independent research windows.
/// Integrity commitments do not prove timestamp, source authenticity, independence,
/// causal inference or permission to trade. No execution or promotion methods.
/// </summary>
public static class RacScientificFamilyProtocol
{
    public const decimal FamilyAlpha = RacShadowOverfitDiagnostics.FamilyWiseAlpha;
    private const decimal BaselineCost = .0015m;
    private const decimal StressCost = .003m;
    private const int MaximumHypotheses = 240;
    private const int ExpectedEvidencePerHypothesis = 12;

    public sealed record Hypothesis(string Statement, ResearchExperimentPlan.Row Baseline,
        ResearchExperimentPlan.Row Stress);
    public sealed record RegisteredHypothesis(string Id, string Statement, ResearchExperimentPlan.Row Baseline,
        ResearchExperimentPlan.Row Stress, string BaselineFreeze, string StressFreeze);
    public sealed record Protocol(string Id, string HistoricalManifestId, DateTimeOffset FrozenUtc,
        IndependentResearchWindow Window, IReadOnlyList<RegisteredHypothesis> Hypotheses)
    {
        public bool TradingAuthorized => false;
    }
    public sealed record Observed(string HypothesisId, IndependentResearchArchiveEvidence.Record Record);
    public sealed record RowResult(string HypothesisId, string Status, decimal? RawP, decimal? AdjustedP,
        IReadOnlyList<string> Reasons);
    public sealed record Result(string ProtocolId, int FamilySize, bool FamilyComplete,
        IReadOnlyList<RowResult> Rows)
    {
        public bool TradingAuthorized => false;
        public bool ScientificValidated => false;
        public string Mode => "RESEARCH_ONLY_DESCRIPTIVE_SCREEN";
    }

    public static Protocol Create(IReadOnlyList<Hypothesis> hypotheses, string historicalManifestId,
        DateTimeOffset frozenUtc, IndependentResearchWindow window)
    {
        ArgumentNullException.ThrowIfNull(hypotheses);
        if (hypotheses.Count is < 1 or > MaximumHypotheses || !IsDigest(historicalManifestId))
            throw new ArgumentException("Invalid hypothesis family or historical manifest.");
        if (window != IndependentResearchWindow.V1 && window != IndependentResearchWindow.V2 ||
            !window.CanFreeze(frozenUtc))
            throw new ArgumentException("Family must be frozen before its known independent window.");
        var canonicalManifest = historicalManifestId.ToUpperInvariant();
        frozenUtc = frozenUtc.ToUniversalTime();
        var registered = hypotheses.Select(h =>
        {
            if (h is null || string.IsNullOrWhiteSpace(h.Statement) || h.Statement.Length > 500 ||
                h.Statement.Any(char.IsControl) || h.Baseline?.Parameters is null || h.Stress?.Parameters is null ||
                h.Baseline.Symbol != h.Stress.Symbol ||
                h.Baseline.Parameters.SlippagePctPerSide != .05m ||
                h.Stress.Parameters != (h.Baseline.Parameters with { SlippagePctPerSide = .20m }))
                throw new ArgumentException("Hypothesis must specify one matching baseline/stress pair.");
            var id = ResearchExperimentIdentity.Create(h.Baseline);
            var engine = ResearchEngineCatalog.Current.Id;
            return new RegisteredHypothesis(id, h.Statement, h.Baseline, h.Stress,
                IndependentResearchFreeze.Create(h.Baseline, engine, canonicalManifest, frozenUtc, window),
                IndependentResearchFreeze.Create(h.Stress, engine, canonicalManifest, frozenUtc, window));
        }).OrderBy(h => h.Id, StringComparer.Ordinal).ToArray();
        if (registered.Select(h => h.Id).Distinct(StringComparer.Ordinal).Count() != registered.Length)
            throw new ArgumentException("Duplicate hypothesis configuration.");

        var id = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SCIENTIFIC_FAMILY_V1",
            Engine = ResearchEngineCatalog.Current.Id,
            HistoricalManifest = canonicalManifest,
            Frozen = frozenUtc,
            Window = window,
            Alpha = FamilyAlpha,
            PrimaryCost = StressCost,
            MinimumNonzeroMonths = RacShadowOverfitDiagnostics.MinimumNonzeroMonthsForScreen,
            Method = "ONE_SIDED_SIGN_BONFERRONI_AND_EXISTING_INDEPENDENT_GATE",
            Hypotheses = registered.Select(h => new { h.Id, h.Statement, h.BaselineFreeze, h.StressFreeze }).ToArray()
        })));
        return new Protocol(id, canonicalManifest, frozenUtc, window, Array.AsReadOnly(registered));
    }
    public static Result Evaluate(Protocol protocol, string expectedProtocolId,
        IReadOnlyList<Observed> observed, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        ArgumentNullException.ThrowIfNull(observed);
        if (protocol.Hypotheses is null || protocol.Hypotheses.Count is < 1 or > MaximumHypotheses ||
            protocol.Hypotheses.Any(h => h is null) ||
            !IsDigest(expectedProtocolId))
            throw new ArgumentException("Missing expected family identity.");
        var expected = Create(protocol.Hypotheses.Select(h => new Hypothesis(h.Statement,h.Baseline,h.Stress)).ToArray(),
            protocol.HistoricalManifestId, protocol.FrozenUtc, protocol.Window);
        if (expected.Id != expectedProtocolId || expected.Id != protocol.Id ||
            !expected.Hypotheses.SequenceEqual(protocol.Hypotheses))
            throw new ArgumentException("Family commitment mismatch.");

        if (!expected.Window.IsComplete(asOf))
            return new Result(expected.Id, expected.Hypotheses.Count, false, Array.AsReadOnly(
                expected.Hypotheses.Select(h => Pending(h.Id, "VALIDATION_PENDING")).ToArray()));

        var ids = expected.Hypotheses.Select(h => h.Id).ToHashSet(StringComparer.Ordinal);
        if (observed.Count > expected.Hypotheses.Count * ExpectedEvidencePerHypothesis ||
            observed.Any(o => o is null || o.HypothesisId is null || !ids.Contains(o.HypothesisId)))
            throw new ArgumentException("Unexpected hypothesis evidence.");
        var grouped = observed.ToLookup(o => o.HypothesisId, StringComparer.Ordinal);
        var provisional = new List<RowResult>(expected.Hypotheses.Count);
        var provenance = new List<(string Symbol,DateOnly Month,string Hash,string HypothesisId)>();
        foreach (var h in expected.Hypotheses)
        {
            var records = grouped[h.Id].Select(o => o.Record).ToArray();
            if (records.Any(record => !VerifyRecord(record,h,expected)) ||
                records.Select(r => (r.Evidence.Month,r.Evidence.Cost)).Distinct().Count() != records.Length)
            {
                provisional.Add(Pending(h.Id, "INVALID_EVIDENCE"));
                continue;
            }
            provenance.AddRange(records.Select(r =>
                (h.Baseline.Symbol,r.Evidence.Month,r.SourceSha256.ToUpperInvariant(),h.Id)));
            if (records.Length != ExpectedEvidencePerHypothesis)
            {
                provisional.Add(Pending(h.Id, "EVIDENCE_PENDING"));
                continue;
            }

            var evidence = records.Select(r => r.Evidence).ToArray();
            string[] reasons;
            try { reasons = IndependentResearchGate.Evaluate(evidence, asOf, expected.Window); }
            catch (OverflowException) { provisional.Add(Pending(h.Id, "INVALID_EVIDENCE")); continue; }
            if (reasons.Contains("INVALID_METRICS") || reasons.Contains("INCOMPLETE_OR_DUPLICATE_EVIDENCE"))
            {
                provisional.Add(new RowResult(h.Id,"INVALID_EVIDENCE",null,null,Array.AsReadOnly(reasons)));
                continue;
            }
            var stress = evidence.Where(e => e.Cost == StressCost).ToArray();
            var positive = stress.Count(e => e.Profit > e.Loss);
            var nonzero = stress.Count(e => e.Profit != e.Loss);
            var p = RacShadowOverfitDiagnostics.OneSidedSignTest(positive,nonzero);
            var adjusted = Math.Min(1m,p * expected.Hypotheses.Count);
            var status = reasons.Length > 0 ? "RESEARCH_REJECTED" :
                nonzero < RacShadowOverfitDiagnostics.MinimumNonzeroMonthsForScreen ? "INSUFFICIENT_NONZERO_MONTHS" :
                adjusted >= FamilyAlpha ? "NOT_SIGNIFICANT_AFTER_FAMILY_CORRECTION" :
                "DESCRIPTIVE_HUMAN_REVIEW_ONLY";
            provisional.Add(new RowResult(h.Id,status,p,adjusted,Array.AsReadOnly(reasons)));
        }

        // Same asset/month must use one common archive across hypotheses and costs.
        var conflicts = provenance.GroupBy(x => (x.Symbol,x.Month))
            .Where(g => g.Select(x => x.Hash).Distinct(StringComparer.Ordinal).Count() != 1)
            .SelectMany(g => g.Select(x => x.HypothesisId)).ToHashSet(StringComparer.Ordinal);
        if (conflicts.Count > 0)
            provisional = provisional.Select(r => conflicts.Contains(r.HypothesisId) ?
                new RowResult(r.HypothesisId,"INVALID_EVIDENCE",null,null,
                    Array.AsReadOnly(new[] { "CONFLICTING_ARCHIVE_PROVENANCE" })) : r).ToList();

        var complete = provisional.All(r => r.Status is not ("EVIDENCE_PENDING" or "INVALID_EVIDENCE"));
        // No partial-family p values or positive selection, even after the window closes.
        if (!complete)
            provisional = provisional.Select(r => r.RawP is null ? r :
                r with { RawP=null, AdjustedP=null, Status=r.Status=="RESEARCH_REJECTED" ?
                    "RESEARCH_REJECTED" : "FAMILY_INCOMPLETE" }).ToList();
        return new Result(expected.Id,expected.Hypotheses.Count,complete,provisional.AsReadOnly());
    }

    private static bool VerifyRecord(IndependentResearchArchiveEvidence.Record? record, RegisteredHypothesis h, Protocol protocol)
    {
        if (record?.Evidence is null || !IsDigest(record.SourceSha256) ||
            !IsDigest(record.ExecutionId) || !IsDigest(record.FreezeId) || !IsDigest(record.Digest))
            return false;
        var row = record.Evidence.Cost switch
        {
            BaselineCost => h.Baseline,
            StressCost => h.Stress,
            _ => null
        };
        return row is not null && IndependentResearchArchiveEvidence.Verify(record,row,protocol.HistoricalManifestId,
            protocol.FrozenUtc,protocol.Window);
    }

    private static RowResult Pending(string id,string status) =>
        new(id,status,null,null,Array.AsReadOnly(new[] { status }));

    private static bool IsDigest(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
