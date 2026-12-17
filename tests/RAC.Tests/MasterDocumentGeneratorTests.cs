using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterDocumentGeneratorTests
{
    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "rac-master-generator-" + Guid.NewGuid().ToString("N"));
        public string Docs => Path.Combine(Root, "docs");
        public string Inventory => Path.Combine(Docs, "RAC-MASTER-INVENTARIO.md");
        public string History => Path.Combine(Docs, "RAC-MASTER-HISTORICO.md");
        public Fixture()
        {
            Directory.CreateDirectory(Path.Combine(Docs, "history"));
            var lines = new List<string> { "# Etapa 11", "" };
            for (int i = 1; i <= 6; i++)
                for (int j = 1; j <= 89; j++)
                    lines.Add($"- [ ] 11.{i:D2}.{j:D2} Requisito de teste {i:D2}-{j:D2}");
            File.WriteAllLines(Path.Combine(Docs, "ETAPA-11-TESTE.md"), lines);
            File.WriteAllText(Path.Combine(Docs, "history", "MVP-1.5.1.md"), "# Primeiro\n");
            File.WriteAllText(Path.Combine(Docs, "history", "MVP-1.5.10.md"), "# Decimo\n");
            File.WriteAllText(Path.Combine(Docs, "history", "MVP-1.5.1-VERIFICATION.md"), "# Verificacao\n");
            File.WriteAllText(Path.Combine(Root, "README.md"), "# Root\n");
        }
        public void Dispose() => Directory.Delete(Root, true);
    }

    [Fact]
    public void Deterministic_generation_preserves_534_ids_and_legacy_history_order()
    {
        using var fixture = new Fixture();
        var first = MasterDocumentGenerator.Analyze(fixture.Root);
        var second = MasterDocumentGenerator.Analyze(fixture.Root);
        Assert.Equal(534, first.requirements);
        Assert.Equal(first, second);
        Assert.Contains("Total: 534 subetapas.", first.inventory);
        Assert.Equal(534, first.inventory.Split('\n').Count(s => s.StartsWith("- [ ] **11.")));
        var firstPosition = first.history.IndexOf("## [docs/history/MVP-1.5.1.md]", StringComparison.Ordinal);
        var tenthPosition = first.history.IndexOf("## [docs/history/MVP-1.5.10.md]", StringComparison.Ordinal);
        var suffixPosition = first.history.IndexOf("## [docs/history/MVP-1.5.1-VERIFICATION.md]", StringComparison.Ordinal);
        Assert.True(firstPosition >= 0 && firstPosition < tenthPosition && tenthPosition < suffixPosition);
        Assert.Contains("## [README.md](../README.md)", first.history);
        Assert.Equal(5, first.documents); // 1 stage + 3 history + README
        Assert.Equal(539, first.records); // 534 checklist entries + 5 headings
    }

    [Fact]
    public void Check_only_never_writes_and_opt_in_write_is_idempotent()
    {
        using var fixture = new Fixture();
        Assert.Throws<InvalidOperationException>(() => MasterDocumentGenerator.Generate(fixture.Root, check: true));
        Assert.False(File.Exists(fixture.Inventory));
        Assert.False(File.Exists(fixture.History));
        Assert.Throws<InvalidOperationException>(() => MasterDocumentGenerator.Generate(fixture.Root));
        MasterDocumentGenerator.Generate(fixture.Root, allowWrite: true);
        var before = File.ReadAllBytes(fixture.Inventory);
        var historyBefore = File.ReadAllBytes(fixture.History);
        MasterDocumentGenerator.Generate(fixture.Root, check: true);
        MasterDocumentGenerator.Generate(fixture.Root, allowWrite: true);
        Assert.Equal(before, File.ReadAllBytes(fixture.Inventory));
        Assert.Equal(historyBefore, File.ReadAllBytes(fixture.History));
        File.AppendAllText(fixture.History, "# Divergencia\n");
        Assert.Throws<InvalidOperationException>(() => MasterDocumentGenerator.Generate(fixture.Root, check: true));
        Assert.Equal(before, File.ReadAllBytes(fixture.Inventory));
    }

    [Fact]
    public void Duplicate_or_incomplete_inventory_fails_before_writing_anything()
    {
        using var fixture = new Fixture();
        MasterDocumentGenerator.Generate(fixture.Root, allowWrite: true);
        var before = File.ReadAllBytes(fixture.Inventory);
        var historyBefore = File.ReadAllBytes(fixture.History);
        var stage = Path.Combine(fixture.Docs, "ETAPA-11-TESTE.md");
        File.AppendAllText(stage, "- [ ] 11.01.01 Repetido\n");
        Assert.Throws<InvalidDataException>(() => MasterDocumentGenerator.Generate(fixture.Root, allowWrite: true));
        Assert.Equal(before, File.ReadAllBytes(fixture.Inventory));
        Assert.Equal(historyBefore, File.ReadAllBytes(fixture.History));
        File.WriteAllText(stage, "- [ ] 11.01.01 Apenas um\n");
        Assert.Throws<InvalidDataException>(() => MasterDocumentGenerator.Generate(fixture.Root, allowWrite: true));
        Assert.Equal(before, File.ReadAllBytes(fixture.Inventory));
    }

    [Fact]
    public void Ignores_generated_master_files_and_superpowers_from_history()
    {
        using var fixture = new Fixture();
        Directory.CreateDirectory(Path.Combine(fixture.Docs, "superpowers"));
        File.WriteAllText(Path.Combine(fixture.Docs, "superpowers", "SKILL.md"), "# Ignorado\n");
        File.WriteAllText(Path.Combine(fixture.Docs, "RAC-MASTER-SAMPLE.md"), "# Ignorado\n");
        var report = MasterDocumentGenerator.Analyze(fixture.Root);
        Assert.DoesNotContain("superpowers/SKILL.md", report.history);
        Assert.DoesNotContain("RAC-MASTER-SAMPLE.md", report.history);
    }
}
