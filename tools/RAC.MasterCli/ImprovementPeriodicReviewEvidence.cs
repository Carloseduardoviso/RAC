using System.Security.Cryptography;

namespace RAC.MasterCli;

// Explicit local file comparison only: no custody, reviewer identity or approval.
public static class ImprovementPeriodicReviewEvidence
{
    public sealed record Result(string id, string estado, int bytes,
        string hashDeclarado, string hashCalculado, bool hashCorresponde,
        bool identidadeVerificada, bool custodiaVerificada, bool revisaoHomologada,
        bool implantacaoAutorizada, bool operacaoFinanceiraAutorizada);

    public static Result Verify(ImprovementPeriodicReviewHistory.History history,
        DateOnly asOf, string id, string path)
    {
        ImprovementPeriodicReviewHistory.Latest(history, asOf);
        var entry = history.revisoes.SingleOrDefault(e => e.id == id)
            ?? throw new InvalidDataException("Declaracao de revisao nao encontrada.");
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 1 or > 1_048_576)
            throw new InvalidDataException("Arquivo de evidencia deve ter entre 1 byte e 1 MiB.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("Arquivo mudou durante a leitura.");
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var match = string.Equals(digest, entry.sha256, StringComparison.Ordinal);
        return new(id, match ? "HASH_MATCH_ONLY" : "HASH_MISMATCH", bytes.Length,
            entry.sha256, digest, match, false, false, false, false, false);
    }
}
