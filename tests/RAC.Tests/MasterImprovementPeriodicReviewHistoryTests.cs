using System.Text.Json;
using RAC.MasterCli;
using static RAC.MasterCli.ImprovementPeriodicReviewHistory;

namespace RAC.Tests;

public sealed class MasterImprovementPeriodicReviewHistoryTests
{
    private static readonly DateOnly Today = new(2026, 12, 19);
    private static Entry EntryAt(string id, DateOnly date) => new(id, date, "Revisor sintetico",
        "Documento sintetico", new string('A', 64),
        ["PRIORIDADES_E_DEPENDENCIAS", "CAPACIDADE_E_CUSTOS", "BENEFICIOS_E_EVIDENCIAS",
         "INCIDENTES_E_RISCOS", "PENDENCIAS_E_REVISAO_INDEPENDENTE"]);

    [Fact]
    public void Empty_history_does_not_invent_a_review_and_latest_is_order_independent()
    {
        Assert.Null(Latest(new(1, []), Today));
        var newer = EntryAt("REV-PER-000002", Today);
        var older = EntryAt("REV-PER-000001", Today.AddDays(-2));
        Assert.Equal(Today, Latest(new(1, [newer, older]), Today));
    }

    [Fact]
    public void Rejects_duplicate_future_or_incomplete_declarations()
    {
        var valid = EntryAt("REV-PER-000001", Today);
        Assert.Throws<InvalidDataException>(() => Latest(new(1, [valid, valid]), Today));
        foreach (var bad in new[] {
            valid with { data = Today.AddDays(1) },
            valid with { declaradoPor = "" },
            valid with { sha256 = "invalid" },
            valid with { pauta = ["INCIDENTES_E_RISCOS"] } })
            Assert.Throws<InvalidDataException>(() => Latest(new(1, [bad]), Today));
    }

    [Fact]
    public void File_reader_rejects_unknown_and_duplicate_json_properties()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new History(1, [EntryAt("REV-PER-000001", Today)])));
            Assert.Equal(Today, ReadLatest(path, Today));
            File.WriteAllText(path, """{"schemaVersion":1,"revisoes":[],"aprovado":true}""");
            Assert.Throws<JsonException>(() => ReadLatest(path, Today));
            File.WriteAllText(path, """{"schemaVersion":1,"schemaVersion":1,"revisoes":[]}""");
            Assert.Throws<JsonException>(() => ReadLatest(path, Today));
        }
        finally { File.Delete(path); }
    }
}
