using System.Text.Json;
using RAC.Api;

namespace RAC.Tests;

public sealed class RacImprovementDashboardTests
{
    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(),
            "rac-improvements-view-" + Guid.NewGuid().ToString("N"));
        public string Docs => Path.Combine(Root, "docs");
        public Fixture()
        {
            Directory.CreateDirectory(Docs);
            Write("RAC-MELHORIAS-REGISTRO.json", """
            [{"id":"MEL-000001","titulo":"Melhoria segura","tipo":"SOLICITACAO",
            "status":"PROPOSTA","requisito":"44.09","responsavel":"",
            "criadoUtc":"2026-12-17T10:00:00Z"}]
            """);
            Write("RAC-MELHORIAS-TRIAGEM.json", """
            {"schemaVersion":2,"modo":"SOMENTE_LEITURA",
            "resultados":[{"id":"MEL-000001","statusTriagem":"VINCULO_VALIDO"}]}
            """);
            Write("RAC-MELHORIAS-AVALIACAO.json", """
            {"schemaVersion":1,"modo":"SOMENTE_LEITURA",
            "avaliacoes":[{"id":"MEL-000001","statusProposta":"PROPOSTA",
            "estadoAvaliacao":"INFORMACOES_PENDENTES"}]}
            """);
            Write("RAC-MELHORIAS-PRIORIZACAO.json", """
            {"schemaVersion":1,"modo":"SOMENTE_LEITURA",
            "propostas":[{"id":"MEL-000001","titulo":"Melhoria segura",
            "statusProposta":"PROPOSTA","prioridadeProposta":"NAO_DEFINIDA",
            "estadoPlanejamento":"AVALIACAO_PENDENTE_OU_RESTRITA",
            "pendencias":["REVISAR_AVALIACAO"]}]}
            """);
            Write("RAC-MELHORIAS-EXPERIMENTOS.json", """
            {"schemaVersion":1,"modo":"SOMENTE_LEITURA","itens":[]}
            """);
            Write("RAC-MELHORIAS-REVISAO-DESEMPENHO.json", """
            {"schemaVersion":1,"modo":"SOMENTE_LEITURA",
            "itens":[{"observacao":{"id":"REV-000001",
            "componente":"Revisao documental"},"recomendacao":"INVESTIGAR_CORRECAO"}]}
            """);
        }
        public void Write(string file, string json) => File.WriteAllText(Path.Combine(Docs, file), json);
        public void Dispose() => Directory.Delete(Root, true);
    }

    [Fact]
    public void Reads_conservative_snapshot_with_no_activation()
    {
        using var fixture = new Fixture();
        var report = RacImprovementDashboard.Read(fixture.Root);
        Assert.Equal("SOMENTE_LEITURA", report.modo);
        Assert.True(report.somenteLeitura);
        Assert.False(report.aprovacaoAutorizada);
        Assert.False(report.ativacaoAutorizada);
        Assert.False(report.operacaoFinanceiraAutorizada);
        Assert.Equal(1, report.total);
        Assert.Equal(1, report.pendentes);
        Assert.Single(report.propostas);
        Assert.Equal("MEL-000001", report.propostas[0].id);
        Assert.False(report.propostas[0].aprovadoPelaFerramenta);
        Assert.Equal("PROPOSTA", report.propostas[0].status);
        Assert.Equal("NAO_DEFINIDA", report.propostas[0].prioridade);
        Assert.Single(report.historico);
        Assert.False(report.historico[0].evidenciaVerificada);
    }

    [Fact]
    public void Rejects_inconsistent_status_in_derived_report()
    {
        using var fixture = new Fixture();
        var path = "RAC-MELHORIAS-AVALIACAO.json";
        fixture.Write(path, """
        {"schemaVersion":1,"modo":"SOMENTE_LEITURA",
        "avaliacoes":[{"id":"MEL-000001","statusProposta":"APROVADA"}]}
        """);
        Assert.Throws<InvalidDataException>(() => RacImprovementDashboard.Read(fixture.Root));
    }

    [Fact]
    public void Rejects_duplicate_ids_and_orphan_reports()
    {
        using var fixture = new Fixture();
        var registry = Path.Combine(fixture.Docs, "RAC-MELHORIAS-REGISTRO.json");
        var raw = File.ReadAllText(registry);
        using var json = JsonDocument.Parse(raw);
        var entry = json.RootElement[0].GetRawText();
        fixture.Write("RAC-MELHORIAS-REGISTRO.json", "[" + entry + "," + entry + "]");
        Assert.Throws<InvalidDataException>(() => RacImprovementDashboard.Read(fixture.Root));

        File.WriteAllText(registry, raw);
        fixture.Write("RAC-MELHORIAS-TRIAGEM.json", """
        {"schemaVersion":2,"modo":"SOMENTE_LEITURA",
        "resultados":[{"id":"MEL-000002","statusTriagem":"VINCULO_VALIDO"}]}
        """);
        Assert.Throws<InvalidDataException>(() => RacImprovementDashboard.Read(fixture.Root));
    }

    [Fact]
    public void Rejects_unknown_state_and_unapproved_mode()
    {
        using var fixture = new Fixture();
        fixture.Write("RAC-MELHORIAS-REGISTRO.json", """
        [{"id":"MEL-000001","titulo":"Melhoria segura",
        "status":"ATIVAR_REAL","requisito":"44.09"}]
        """);
        Assert.Throws<InvalidDataException>(() => RacImprovementDashboard.Read(fixture.Root));

        fixture.Write("RAC-MELHORIAS-REGISTRO.json", """
        [{"id":"MEL-000001","titulo":"Melhoria segura",
        "status":"PROPOSTA","requisito":"44.09"}]
        """);
        fixture.Write("RAC-MELHORIAS-EXPERIMENTOS.json", """
        {"schemaVersion":1,"modo":"EXECUTAR","itens":[]}
        """);
        Assert.Throws<InvalidDataException>(() => RacImprovementDashboard.Read(fixture.Root));
    }

    [Fact]
    public void Missing_or_corrupted_documents_fail_closed()
    {
        using var fixture = new Fixture();
        File.Delete(Path.Combine(fixture.Docs, "RAC-MELHORIAS-PRIORIZACAO.json"));
        Assert.Throws<FileNotFoundException>(() => RacImprovementDashboard.Read(fixture.Root));
        fixture.Write("RAC-MELHORIAS-PRIORIZACAO.json", "{invalid-json");
        Assert.ThrowsAny<JsonException>(() => RacImprovementDashboard.Read(fixture.Root));
    }
}