namespace RAC.MasterCli;

// 44.10: advisory review cadence, not a scheduler or deployment plan.
public static class ImprovementPeriodicReview
{
    public sealed record Plan(DateOnly dataReferencia, DateOnly? ultimaRevisaoDeclarada,
        DateOnly? proximaRevisaoMensalSugerida, bool revisaoIndicada,
        string[] motivos, string[] incidentesDeclarados, string[] pauta,
        bool revisaoHumanaObrigatoria, bool evidenciasVerificadas,
        bool implantacaoAutorizada, bool operacaoFinanceiraAutorizada);

    public static Plan Analyze(ImprovementPerformanceReview.ReviewReport report,
        DateOnly asOf, DateOnly? lastReview)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (asOf == default || asOf.Year == 9999 || report.dataReferencia == default ||
            report.dataReferencia > asOf || lastReview == default(DateOnly) || lastReview > asOf)
            throw new ArgumentException("Datas de revisao invalidas.");
        var next = lastReview?.AddMonths(1);
        var reasons = new List<string>();
        if (lastReview is null) reasons.Add("ULTIMA_REVISAO_NAO_INFORMADA");
        else if (next <= asOf) reasons.Add("REVISAO_MENSAL_INDICADA");
        if (asOf.DayNumber - report.dataReferencia.DayNumber > 30)
            reasons.Add("ATUALIZAR_OBSERVACOES");
        var incidents = report.itens.Select(i => i.observacao)
            .Where(o => o.categoria == "INCIDENTE" &&
                (o.severidade is null or "CRITICA" or "ALTA") &&
                (lastReview is null || o.fim >= lastReview ||
                    o.estadoIncidente != "ENCERRADO_DECLARADO"))
            .Select(o => o.id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (incidents.Length > 0) reasons.Add("REVISAR_INCIDENTES_RELEVANTES_DECLARADOS");
        if (report.registrosSemRevisao.Length > 0) reasons.Add("TRIAR_REGISTROS_SEM_REVISAO");
        return new(asOf, lastReview, next, reasons.Count > 0, reasons.ToArray(), incidents,
            ["PRIORIDADES_E_DEPENDENCIAS", "CAPACIDADE_E_CUSTOS", "BENEFICIOS_E_EVIDENCIAS",
                "INCIDENTES_E_RISCOS", "PENDENCIAS_E_REVISAO_INDEPENDENTE"],
            true, false, false, false);
    }
}
