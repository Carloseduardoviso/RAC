using RAC.Application;

namespace RAC.Tests;

public sealed class RacScientificFamilyProtocolTests
{
    private static readonly IndependentResearchWindow Window = IndependentResearchWindow.V2;
    private static readonly DateTimeOffset Frozen = new(2026,12,15,0,0,0,TimeSpan.Zero);
    private static readonly DateTimeOffset Complete = new(2027,7,1,0,0,0,TimeSpan.Zero);
    private static readonly string Source = new('A',64);

    private static RacScientificFamilyProtocol.Hypothesis Candidate(string symbol)
    {
        var rows = ResearchExperimentPlan.Build([symbol]);
        var baseline = rows.First(x => x.Parameters.SlippagePctPerSide == .05m);
        var stress = rows.Single(x => x.Symbol == baseline.Symbol &&
            x.Parameters == (baseline.Parameters with { SlippagePctPerSide = .20m }));
        return new("Predeclared positive net monthly effect", baseline, stress);
    }

    private static RacScientificFamilyProtocol.Protocol Plan(params string[] symbols) =>
        RacScientificFamilyProtocol.Create(symbols.Select(Candidate).ToArray(), Source, Frozen, Window);

    private static RacScientificFamilyProtocol.Observed[] Evidence(RacScientificFamilyProtocol.Protocol protocol,
        bool allPositive = false)
    {
        return protocol.Hypotheses.SelectMany((h,i) =>
            new[] { h.Baseline, h.Stress }.SelectMany(row =>
            Enumerable.Range(0,6).Select(month =>
            {
                var m = Window.Start.AddMonths(month);
                var e = new IndependentResearchGate.Evidence(m,
                    (row.Parameters.FeePctPerSide + row.Parameters.SlippagePctPerSide)/100,
                    5, allPositive || i==0 ? 3 : 1, allPositive || i==0 ? 1 : 3, 1, false);
                var freeze = IndependentResearchFreeze.Create(row, ResearchEngineCatalog.Current.Id,
                    protocol.HistoricalManifestId, protocol.FrozenUtc, Window);
                var execution = IndependentResearchArchiveEvidence.ExecutionIdentity(row, Source, m, freeze, Window);
                var record = new IndependentResearchArchiveEvidence.Record(execution,freeze,Source,e,
                    IndependentResearchArchiveEvidence.Digest(execution,freeze,e));
                return new RacScientificFamilyProtocol.Observed(h.Id,record);
            }))).ToArray();
    }

    [Fact]
    public void Manifest_binds_predeclared_family_and_statement_independent_of_input_order()
    {
        var a = Candidate("BTCUSDT");
        var b = Candidate("ETHUSDT");
        var p = RacScientificFamilyProtocol.Create([a,b],Source,Frozen,Window);
        Assert.Equal(p.Id,RacScientificFamilyProtocol.Create([b,a],Source,Frozen,Window).Id);
        Assert.NotEqual(p.Id,RacScientificFamilyProtocol.Create([a with { Statement = "Changed" },b],Source,Frozen,Window).Id);
        Assert.Throws<ArgumentException>(()=>RacScientificFamilyProtocol.Create([a,a],Source,Frozen,Window));
        Assert.Throws<ArgumentException>(()=>RacScientificFamilyProtocol.Create([a with { Stress=b.Stress }],Source,Frozen,Window));
        Assert.Throws<ArgumentException>(()=>RacScientificFamilyProtocol.Create([a],Source,Complete,Window));
        Assert.Throws<ArgumentException>(()=>RacScientificFamilyProtocol.Evaluate(p with { HistoricalManifestId = new string('B',64) },p.Id,[],Complete));
    }

    [Fact]
    public void Before_independent_window_closes_no_p_values_or_review_are_returned()
    {
        var p = Plan("BTCUSDT","ETHUSDT");
        var result = RacScientificFamilyProtocol.Evaluate(p,p.Id,Evidence(p),Complete.AddSeconds(-1));
        Assert.False(result.FamilyComplete);
        Assert.False(result.TradingAuthorized);
        Assert.Equal(2,result.Rows.Count);
        Assert.All(result.Rows,r=>
        {
            Assert.Null(r.AdjustedP);
            Assert.Equal("VALIDATION_PENDING",r.Status);
        });
    }

    [Fact]
    public void Complete_family_adjusts_for_every_hypothesis_and_preserves_negative_results()
    {
        var p = Plan("BTCUSDT","ETHUSDT");
        var result = RacScientificFamilyProtocol.Evaluate(p,p.Id,Evidence(p),Complete);
        Assert.True(result.FamilyComplete);
        Assert.False(result.TradingAuthorized);
        var positive = Assert.Single(result.Rows,r=>r.Status=="DESCRIPTIVE_HUMAN_REVIEW_ONLY");
        Assert.Equal(.03125m,positive.AdjustedP);
        var negative = Assert.Single(result.Rows,r=>r.Status=="RESEARCH_REJECTED");
        Assert.Equal(1m,negative.AdjustedP);
        Assert.Equal(2,result.FamilySize);
    }

    [Fact]
    public void Larger_family_cannot_drop_tests_to_obtain_significance()
    {
        var p = Plan("BTCUSDT","ETHUSDT","DOGEUSDT","SOLUSDT");
        var result = RacScientificFamilyProtocol.Evaluate(p,p.Id,Evidence(p,true),Complete);
        Assert.True(result.FamilyComplete);
        Assert.All(result.Rows,r=>
        {
            Assert.Equal(.0625m,r.AdjustedP);
            Assert.Equal("NOT_SIGNIFICANT_AFTER_FAMILY_CORRECTION",r.Status);
        });
    }

    [Fact]
    public void Missing_or_modified_evidence_prevents_complete_family_and_selective_review()
    {
        var p = Plan("BTCUSDT","ETHUSDT");
        var rows = Evidence(p,true);
        var missing = RacScientificFamilyProtocol.Evaluate(p,p.Id,
            rows.Where(x=>x.HypothesisId==p.Hypotheses[0].Id).ToArray(),Complete);
        Assert.False(missing.FamilyComplete);
        Assert.Equal(2,missing.Rows.Count);
        Assert.Contains(missing.Rows,r=>r.Status=="EVIDENCE_PENDING");
        Assert.DoesNotContain(missing.Rows,r=>r.Status=="DESCRIPTIVE_HUMAN_REVIEW_ONLY");

        rows[0] = rows[0] with { Record = rows[0].Record with { Digest = new string('B',64) } };
        var tampered = RacScientificFamilyProtocol.Evaluate(p,p.Id,rows,Complete);
        Assert.False(tampered.FamilyComplete);
        Assert.Contains(tampered.Rows,r=>r.Status=="INVALID_EVIDENCE");
        Assert.DoesNotContain(tampered.Rows,r=>r.Status=="DESCRIPTIVE_HUMAN_REVIEW_ONLY");
    }
    [Fact]
    public void Conflicting_archive_hashes_for_same_symbol_month_invalidate_family()
    {
        var p = Plan("BTCUSDT");
        var h = p.Hypotheses[0];
        var rows = Evidence(p,true);
        var original = rows[0].Record;
        var source = new string('B',64);
        var execution = IndependentResearchArchiveEvidence.ExecutionIdentity(
            h.Baseline,source,original.Evidence.Month,original.FreezeId,Window);
        var changed = original with
        {
            SourceSha256=source,
            ExecutionId=execution,
            Digest=IndependentResearchArchiveEvidence.Digest(execution,original.FreezeId,original.Evidence)
        };
        Assert.True(IndependentResearchArchiveEvidence.Verify(changed,h.Baseline,
            p.HistoricalManifestId,p.FrozenUtc,Window));
        rows[0] = rows[0] with { Record=changed };
        var result = RacScientificFamilyProtocol.Evaluate(p,p.Id,rows,Complete);
        Assert.False(result.FamilyComplete);
        var row = Assert.Single(result.Rows);
        Assert.Equal("INVALID_EVIDENCE",row.Status);
        Assert.Contains("CONFLICTING_ARCHIVE_PROVENANCE",row.Reasons);
        Assert.Null(row.AdjustedP);
    }
}
