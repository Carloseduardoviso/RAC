using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

// Documentary declarations only. Fingerprints are supplied by humans, not checked
// against a source file; declared reviewers are not authenticated by this CLI.
public static class ImprovementPeriodicReviewHistory
{
    public sealed record Entry(string id, DateOnly data, string declaradoPor, string referencia,
        string sha256, string[] pauta);
    public sealed record History(int schemaVersion, Entry[] revisoes);

    private static readonly string[] RequiredTopics =
        ["PRIORIDADES_E_DEPENDENCIAS", "CAPACIDADE_E_CUSTOS", "BENEFICIOS_E_EVIDENCIAS",
         "INCIDENTES_E_RISCOS", "PENDENCIAS_E_REVISAO_INDEPENDENTE"];
    private static readonly JsonSerializerOptions Strict = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    public static DateOnly? ReadLatest(string path, DateOnly asOf) =>
        Latest(ReadValidated(path, asOf), asOf);

    public static History ReadValidated(string path, DateOnly asOf)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ReadValidated(stream, asOf);
    }

    // The caller owns the stream. Deserialize only the bounded snapshot.
    public static History ReadValidated(Stream stream, DateOnly asOf)
    {
        ReadOnlySpan<byte> bytes = ImprovementBoundedFile.Read(stream);
        if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) bytes = bytes[3..];
        var history = JsonSerializer.Deserialize<History>(bytes, Strict);
        Latest(history, asOf);
        return history!;
    }

    public static DateOnly? Latest(History? history, DateOnly asOf)
    {
        if (asOf == default || history?.schemaVersion != 1 || history.revisoes is null ||
            history.revisoes.Length > 1000)
            throw new InvalidDataException("Historico declarado invalido.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        DateOnly? latest = null;
        foreach (var entry in history.revisoes)
        {
            if (entry is null || !Regex.IsMatch(entry.id ?? "", @"\AREV-PER-[0-9]{6}\z") ||
                !ids.Add(entry.id!) || entry.data == default || entry.data > asOf ||
                !ValidText(entry.declaradoPor, 120) || !ValidText(entry.referencia, 300) ||
                !Regex.IsMatch(entry.sha256 ?? "", @"\A[A-F0-9]{64}\z") ||
                entry.pauta is null || entry.pauta.Length != RequiredTopics.Length ||
                !RequiredTopics.ToHashSet(StringComparer.Ordinal).SetEquals(entry.pauta))
                throw new InvalidDataException("Declaracao de revisao invalida ou duplicada.");
            if (latest is null || entry.data > latest) latest = entry.data;
        }
        return latest;
    }

    private static bool ValidText(string? text, int limit) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= limit && !text.Any(char.IsControl);
}
