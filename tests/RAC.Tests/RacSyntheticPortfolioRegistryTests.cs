using RAC.Application;
using System.Text;
namespace RAC.Tests;

public sealed class RacSyntheticPortfolioRegistryTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Creates_edits_archives_and_lists_multiple_fictional_portfolios()
    {
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A", "Fictional A", At);
        registry.Create("SYNTH_B", "Fictional B", At);
        registry.Edit("SYNTH_A", 1, "Revised A", At.AddMinutes(1));
        registry.Archive("SYNTH_B", 1, At.AddMinutes(2));
        var active = Assert.Single(registry.List());
        Assert.Equal("SYNTH_A", active.Id);
        Assert.Equal("Revised A", active.Name);
        Assert.Equal(2, active.Version);
        Assert.Equal(2, registry.List(includeArchived: true).Count);
        var archived = Assert.Single(registry.List(true), x => x.Id == "SYNTH_B");
        Assert.True(archived.Archived);
        Assert.Equal(2, archived.Version);
        Assert.Equal(new[] { "Fictional A", "Revised A" }, registry.History("SYNTH_A").Select(x => x.Name));
        Assert.All(registry.List(true), x => Assert.False(x.TradingAuthorized));
    }

    [Fact]
    public void Persists_history_in_a_disposable_file_and_reloads_new_instance()
    {
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A", "A", At);
        registry.Edit("SYNTH_A", 1, "B", At.AddMinutes(1));
        registry.Archive("SYNTH_A", 2, At.AddMinutes(2));
        var path = Path.Combine(Path.GetTempPath(), "rac-synthetic-portfolio-" + Guid.NewGuid() + ".json");
        try
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                registry.Save(file);
            RacSyntheticPortfolioRegistry restored;
            using (var file = File.OpenRead(path))
                restored = RacSyntheticPortfolioRegistry.Load(file);
            Assert.Empty(restored.List());
            Assert.Equal(registry.List(true), restored.List(true));
            Assert.Equal(registry.History("SYNTH_A"), restored.History("SYNTH_A"));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Invalid_or_stale_operations_do_not_modify_history()
    {
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A", "A", At);
        Assert.Throws<InvalidOperationException>(() => registry.Create("SYNTH_A", "Other", At));
        Assert.Throws<InvalidOperationException>(() => registry.Edit("SYNTH_A", 2, "B", At.AddMinutes(1)));
        Assert.Throws<InvalidOperationException>(() => registry.Edit("SYNTH_A", 1, "B", At));
        Assert.Throws<ArgumentException>(() => registry.Create("REAL_A", "A", At));
        Assert.Throws<ArgumentException>(() => registry.Edit("SYNTH_A", 1, " ", At.AddMinutes(1)));
        Assert.Single(registry.History("SYNTH_A"));
        registry.Archive("SYNTH_A", 1, At.AddMinutes(1));
        Assert.Throws<InvalidOperationException>(() => registry.Edit("SYNTH_A", 2, "B", At.AddMinutes(2)));
        Assert.Throws<InvalidOperationException>(() => registry.Archive("SYNTH_A", 2, At.AddMinutes(2)));
        Assert.Equal(2, registry.History("SYNTH_A").Count);
    }

    [Fact]
    public void Invalid_persisted_history_is_not_silently_accepted()
    {
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A", "A", At);
        registry.Edit("SYNTH_A", 1, "B", At.AddMinutes(1));
        using var stored = new MemoryStream();
        registry.Save(stored);
        var json = Encoding.UTF8.GetString(stored.ToArray());
        var altered = json.Replace("\"Version\":2", "\"Version\":7", StringComparison.Ordinal);
        Assert.NotEqual(json, altered);
        using var invalid = new MemoryStream(Encoding.UTF8.GetBytes(altered));
        Assert.Throws<InvalidDataException>(() => RacSyntheticPortfolioRegistry.Load(invalid));
        using var malformed = new MemoryStream(Encoding.UTF8.GetBytes("not json"));
        Assert.Throws<InvalidDataException>(() => RacSyntheticPortfolioRegistry.Load(malformed));
    }
}
