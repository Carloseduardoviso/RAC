using System.Security.Cryptography;
using RAC.MasterCli;
using static RAC.MasterCli.ImprovementPeriodicReviewHistory;

namespace RAC.Tests;

public sealed class MasterImprovementPeriodicReviewEvidenceTests
{
    private static readonly DateOnly Today = new(2026, 12, 19);
    private const string Id = "REV-PER-000001";

    private static History HistoryFor(byte[] bytes) =>
        new(1, [new(Id, Today, "Revisor sintetico", "Documento sintetico",
            Convert.ToHexString(SHA256.HashData(bytes)),
            ["PRIORIDADES_E_DEPENDENCIAS", "CAPACIDADE_E_CUSTOS", "BENEFICIOS_E_EVIDENCIAS",
             "INCIDENTES_E_RISCOS", "PENDENCIAS_E_REVISAO_INDEPENDENTE"])]);

    [Fact]
    public void Matching_bytes_never_prove_identity_custody_or_approval()
    {
        var path = Path.GetTempFileName();
        try
        {
            byte[] bytes = [1, 2, 3];
            File.WriteAllBytes(path, bytes);
            var history = HistoryFor(bytes);
            var result = ImprovementPeriodicReviewEvidence.Verify(history, Today, Id, path);
            Assert.True(result.hashCorresponde);
            Assert.Equal("HASH_MATCH_ONLY", result.estado);
            Assert.False(result.identidadeVerificada);
            Assert.False(result.custodiaVerificada);
            Assert.False(result.revisaoHomologada);
            Assert.False(result.implantacaoAutorizada);
            Assert.False(result.operacaoFinanceiraAutorizada);
            File.WriteAllBytes(path, [1, 2, 4]);
            Assert.Equal("HASH_MISMATCH", ImprovementPeriodicReviewEvidence.Verify(history, Today, Id, path).estado);
            Assert.Throws<InvalidDataException>(() => ImprovementPeriodicReviewEvidence.Verify(history, Today,
                "REV-PER-000002", path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Rejects_empty_and_oversized_files()
    {
        var path = Path.GetTempFileName();
        try
        {
            var history = HistoryFor([1]);
            Assert.Throws<InvalidDataException>(() => ImprovementPeriodicReviewEvidence.Verify(history, Today, Id, path));
            using (var file = File.OpenWrite(path)) file.SetLength(1_048_577);
            Assert.Throws<InvalidDataException>(() => ImprovementPeriodicReviewEvidence.Verify(history, Today, Id, path));
        }
        finally { File.Delete(path); }
    }
}
