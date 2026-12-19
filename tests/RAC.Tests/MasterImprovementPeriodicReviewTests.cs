using RAC.MasterCli;
using static RAC.MasterCli.ImprovementPerformanceReview;

namespace RAC.Tests;

public sealed class MasterImprovementPeriodicReviewTests
{
    private static ReviewReport Report(DateOnly date, params ReviewItem[] items) =>
        new(1, "SOMENTE_LEITURA", "TESTE", date, new(1, 0, "NAO_HOMOLOGADO"),
            items.Length, 0, 0, 0, [], items);

    private static ReviewItem Incident(DateOnly date, string severity, string state) =>
        new(new("REV-000001", "INCIDENTE", "44.10", null, "RAC", "LABORATORIO",
            date, date, "Sintetico", "Teste", severity, state, null, null, null),
            "NAO_APLICAVEL", null, "INVESTIGAR_CORRECAO", [], false, true, false, false);

    [Fact]
    public void Monthly_calendar_and_missing_last_review_are_advisory()
    {
        var now = new DateOnly(2026, 2, 28);
        var initial = ImprovementPeriodicReview.Analyze(Report(now), now, null);
        Assert.True(initial.revisaoIndicada);
        Assert.Null(initial.proximaRevisaoMensalSugerida);
        var due = ImprovementPeriodicReview.Analyze(Report(now), now, new DateOnly(2026, 1, 31));
        Assert.True(due.revisaoIndicada);
        Assert.Equal(now, due.proximaRevisaoMensalSugerida);
        Assert.True(due.revisaoHumanaObrigatoria);
        Assert.False(due.evidenciasVerificadas);
        Assert.False(due.implantacaoAutorizada);
        Assert.False(due.operacaoFinanceiraAutorizada);
    }

    [Fact]
    public void Relevant_new_or_unresolved_incidents_trigger_review_not_old_closed_incidents()
    {
        var now = new DateOnly(2026, 12, 19);
        var last = now.AddDays(-10);
        var recent = ImprovementPeriodicReview.Analyze(Report(now, Incident(now, "ALTA", "ENCERRADO_DECLARADO")), now, last);
        Assert.Single(recent.incidentesDeclarados);
        var open = ImprovementPeriodicReview.Analyze(Report(now, Incident(last.AddDays(-1), "CRITICA", "ABERTO")), now, last);
        Assert.True(open.revisaoIndicada);
        var closed = ImprovementPeriodicReview.Analyze(Report(now, Incident(last.AddDays(-1), "ALTA", "ENCERRADO_DECLARADO")), now, last);
        Assert.False(closed.revisaoIndicada);
        Assert.Empty(closed.incidentesDeclarados);
        Assert.Throws<ArgumentException>(() => ImprovementPeriodicReview.Analyze(Report(now), now, now.AddDays(1)));
    }

    [Fact]
    public void Stale_observations_trigger_refresh()
    {
        var now = new DateOnly(2026, 12, 19);
        var plan = ImprovementPeriodicReview.Analyze(Report(now.AddDays(-31)), now, now.AddDays(-1));
        Assert.Contains("ATUALIZAR_OBSERVACOES", plan.motivos);
        Assert.True(plan.revisaoIndicada);
    }
}
