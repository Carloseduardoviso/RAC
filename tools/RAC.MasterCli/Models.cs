using System.Text.Json;
using System.Text.Json.Serialization;

namespace RAC.MasterCli;

public sealed class Improvement
{
    [JsonPropertyName("id")] public string Id {get;set;} = "";
    [JsonPropertyName("tipo")] public string Type {get;set;} = "";
    [JsonPropertyName("titulo")] public string Title {get;set;} = "";
    [JsonPropertyName("descricao")] public string Description {get;set;} = "";
    [JsonPropertyName("origem")] public string Origin {get;set;} = "";
    [JsonPropertyName("requisito")] public string Requirement {get;set;} = "";
    [JsonPropertyName("responsavel")] public string Owner {get;set;} = "";
    [JsonPropertyName("status")] public string Status {get;set;} = "PROPOSTA";
    [JsonPropertyName("criadoUtc")] public string CreatedUtc {get;set;} = "";
    [JsonExtensionData] public Dictionary<string,JsonElement>? AdditionalFields {get;set;}
}

public sealed record Candidate(string requisito, decimal score, string descricao);
public sealed record TechnicalHint(string requisito, string[] codigo, string[] testes,
    string limites, bool revisaoHumanaObrigatoria);
public sealed record TriageItem(string id, string statusTriagem, string requisitoInformado,
    Candidate[] candidatos, string[] registrosRelacionados, bool revisaoHumanaObrigatoria,
    TechnicalHint[] referenciasTecnicas);
public sealed record TriageReport(int schemaVersion, string modo, string politica,
    int total, TriageItem[] resultados);
