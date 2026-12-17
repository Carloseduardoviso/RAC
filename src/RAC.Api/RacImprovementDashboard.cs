using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.Api;

// Documentary snapshot only. Nothing here can approve, schedule or execute improvements.
public static class RacImprovementDashboard
{
    private static readonly Regex IdPattern = new(@"^MEL-\d{6}$", RegexOptions.Compiled);
    private static readonly Regex RequirementPattern = new(@"^\d{2}(\.\d{2})+$", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedStates = new(StringComparer.Ordinal)
    {
        "PROPOSTA", "TRIAGEM", "APROVADA", "PLANEJADA", "EM_EXECUCAO",
        "HOMOLOGADA", "REJEITADA", "ADIADA", "APOSENTADA"
    };
    public sealed record Proposal(string id, string titulo, string tipo, string status,
        string requisito, string responsavel, string criadoUtc, string prioridade,
        string estadoTriagem, string estadoAvaliacao, string estadoPlanejamento,
        string[] pendencias, bool revisaoHumanaObrigatoria, bool aprovadoPelaFerramenta);
    public sealed record Activity(string tipo, string? id, string referencia,
        string descricao, string estado, bool evidenciaVerificada);
    public sealed record Snapshot(string modo, string origem, bool somenteLeitura,
        bool aprovacaoAutorizada, bool ativacaoAutorizada, bool operacaoFinanceiraAutorizada,
        int total, int pendentes, int registrosDeHistorico,
        Proposal[] propostas, Activity[] historico);
    private sealed record RegistryRow(string? id, string? titulo, string? tipo, string? status,
        string? requisito, string? responsavel, string? criadoUtc);
    private static string Docs(string root, string name) => Path.Combine(root, "docs", name);
    private static JsonDocument LoadReport(string root, string name, int version)
    {
        var path = Docs(root, name);
        if (new FileInfo(path).Length > 4_194_304)
            throw new InvalidDataException("Relatorio excede limite de consulta.");
        using var stream = File.OpenRead(path);
        var document = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 24 });
        try
        {
            var obj = document.RootElement;
            if (obj.ValueKind != JsonValueKind.Object ||
                !obj.TryGetProperty("schemaVersion", out var schema) ||
                schema.GetInt32() != version ||
                !obj.TryGetProperty("modo", out var mode) ||
                mode.GetString() != "SOMENTE_LEITURA")
                throw new InvalidDataException("Relatorio invalido: " + name);
            return document;
        }
        catch { document.Dispose(); throw; }
    }
    private static Dictionary<string, JsonElement> Index(JsonElement report, string arrayName, string idProperty)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var item in report.GetProperty(arrayName).EnumerateArray())
        {
            var id = item.GetProperty(idProperty).GetString();
            if (id is null || !IdPattern.IsMatch(id) || !map.TryAdd(id, item))
                throw new InvalidDataException("Relatorio com identificador invalido ou repetido.");
        }
        return map;
    }
    private static string Text(JsonElement obj, string name, string fallback = "")
    {
        if (!obj.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null) return fallback;
        return el.ValueKind == JsonValueKind.String ? el.GetString() ?? fallback : fallback;
    }
    public static Snapshot Read(string root)
    {
        var path = Docs(root, "RAC-MELHORIAS-REGISTRO.json");
        if (new FileInfo(path).Length > 4_194_304)
            throw new InvalidDataException("Registro excede limite de consulta.");
        var registry = JsonSerializer.Deserialize<RegistryRow[]>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Registro de melhorias invalido.");
        if (registry.Length > 10000) throw new InvalidDataException("Registro excede limite de consulta.");
        using var triage = LoadReport(root, "RAC-MELHORIAS-TRIAGEM.json", 2);
        using var assessments = LoadReport(root, "RAC-MELHORIAS-AVALIACAO.json", 1);
        using var plans = LoadReport(root, "RAC-MELHORIAS-PRIORIZACAO.json", 1);
        using var experiments = LoadReport(root, "RAC-MELHORIAS-EXPERIMENTOS.json", 1);
        using var reviews = LoadReport(root, "RAC-MELHORIAS-REVISAO-DESEMPENHO.json", 1);
        var triages = Index(triage.RootElement, "resultados", "id");
        var assessed = Index(assessments.RootElement, "avaliacoes", "id");
        var planned = Index(plans.RootElement, "propostas", "id");
        var proposals = new List<Proposal>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in registry)
        {
            if (item is null || item.id is null || !IdPattern.IsMatch(item.id) || !ids.Add(item.id) ||
                string.IsNullOrWhiteSpace(item.titulo) || item.titulo.Length > 160 ||
                item.status is null || !AllowedStates.Contains(item.status) ||
                (!string.IsNullOrEmpty(item.requisito) && !RequirementPattern.IsMatch(item.requisito)))
                throw new InvalidDataException("Proposta invalida ou repetida.");
            if (!triages.TryGetValue(item.id, out var t) ||
                !assessed.TryGetValue(item.id, out var v) ||
                !planned.TryGetValue(item.id, out var p))
                throw new InvalidDataException("Relatorios de melhorias nao reconciliados.");
            if (Text(v, "statusProposta") != item.status ||
                Text(p, "statusProposta") != item.status ||
                Text(p, "titulo") != item.titulo)
                throw new InvalidDataException("Relatorios de melhorias desatualizados.");
            var pending = p.GetProperty("pendencias").EnumerateArray()
                .Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray();
            proposals.Add(new Proposal(item.id, item.titulo, item.tipo ?? "",
                item.status, item.requisito ?? "", item.responsavel ?? "",
                item.criadoUtc ?? "", Text(p, "prioridadeProposta", "NAO_DEFINIDA"),
                Text(t, "statusTriagem", "NAO_AVALIADO"),
                Text(v, "estadoAvaliacao", "NAO_AVALIADA"),
                Text(p, "estadoPlanejamento", "NAO_PLANEJADO"),
                pending, true, false));
        }
        if (triages.Count != ids.Count || assessed.Count != ids.Count || planned.Count != ids.Count)
            throw new InvalidDataException("Relatorios contem propostas inexistentes.");
        var history = new List<Activity>();
        foreach (var row in experiments.RootElement.GetProperty("itens").EnumerateArray())
        {
            var id = Text(row, "id");
            if (!string.IsNullOrWhiteSpace(id) && !ids.Contains(id))
                throw new InvalidDataException("Experimento associado a proposta inexistente.");
            history.Add(new Activity("EXPERIMENTO", id, "RAC-MELHORIAS-EXPERIMENTOS.json",
                "Protocolo de experimento declarado; nenhuma execucao ou homologacao comprovada.",
                Text(row, "estado", "REVISAO_PENDENTE"), false));
        }
        foreach (var row in reviews.RootElement.GetProperty("itens").EnumerateArray())
        {
            var obs = row.GetProperty("observacao");
            var id = Text(obs, "proposta");
            if (id.Length > 0 && !ids.Contains(id))
                throw new InvalidDataException("Observacao associada a proposta inexistente.");
            history.Add(new Activity("REVISAO_DE_DESEMPENHO", id.Length == 0 ? null : id,
                "RAC-MELHORIAS-REVISAO-DESEMPENHO.json",
                Text(obs, "componente", "Observacao documental"),
                Text(row, "recomendacao", "REVISAO_PENDENTE"), false));
        }
        return new Snapshot("SOMENTE_LEITURA", "ARQUIVOS_DOCUMENTAIS",
            true, false, false, false,
            proposals.Count, proposals.Count(x => x.pendencias.Length > 0),
            history.Count, proposals.OrderBy(x => x.id, StringComparer.Ordinal).ToArray(),
            history.ToArray());
    }
    public static void MapRacImprovements(this WebApplication app, string repositoryRoot)
    {
        app.MapGet("/api/improvements/dashboard", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(Read(repositoryRoot)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                or InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException
                or ArgumentException or OverflowException)
            {
                // Never expose server paths or underlying documentary data errors to browser clients.
                return Results.Problem("Relatorios documentais indisponiveis ou inconsistentes.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireAuthorization("RacRiskReviewer");
    }
}