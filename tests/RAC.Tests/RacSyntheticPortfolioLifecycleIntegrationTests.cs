using RAC.Application;

namespace RAC.Tests;

/// <summary>Offline fixture lifecycle: no API, database, broker or operational authorization.</summary>
public sealed class RacSyntheticPortfolioLifecycleIntegrationTests
{
    private static readonly DateTimeOffset At = new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static string Statement(string account, int closing=1300) =>
        $"source,account,currency,start,end,opening,closing,count\nSYNTH_SOURCE,{account},BRL,2026-01-01,2026-02-01,1000,{closing},2\nline,booked,kind,amount\nSYNTH_1,2026-01-05,Contribution,500\nSYNTH_2,2026-01-08,Expense,200";

    private static RacSyntheticPortfolioRegistry Restore(RacSyntheticPortfolioRegistry registry)
    {
        using var file = new MemoryStream();
        registry.Save(file);
        file.Position = 0;
        return RacSyntheticPortfolioRegistry.Load(file);
    }

    [Fact]
    public void Independent_catalog_entries_and_imported_fixture_totals_survive_registry_recovery()
    {
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A","A",At);
        registry.Create("SYNTH_B","B",At);
        registry.Edit("SYNTH_A",1,"A revised",At.AddDays(1));
        var statements = new Dictionary<string,string>
        {
            ["SYNTH_A"] = Statement("SYNTH_A"),
            ["SYNTH_B"] = Statement("SYNTH_B")
        };
        var before = registry.List().Select(row=>RacSyntheticStatementImport.Evaluate(statements[row.Id])).ToArray();
        var recovered = Restore(registry);
        var after = recovered.List().Select(row=>RacSyntheticStatementImport.Evaluate(statements[row.Id])).ToArray();
        Assert.Equal(2, after.Length);
        Assert.Equal(before.Select(x=>x.EvidenceSha256),after.Select(x=>x.EvidenceSha256));
        Assert.Equal("A revised",recovered.List()[0].Name);
        Assert.All(after,x=> { Assert.True(x.Reconciled); Assert.False(x.TradingAuthorized); Assert.False(x.TransferAuthorized); });
        Assert.Equal("synth_a",Assert.Single(after[0].Accounts).Account.AccountId);
        Assert.Equal("synth_b",Assert.Single(after[1].Accounts).Account.AccountId);
    }

    [Fact]
    public void Archived_history_remains_recoverable_but_is_not_an_active_catalog_entry()
    {
        var registry = new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A","A",At);
        registry.Create("SYNTH_B","B",At);
        registry.Archive("SYNTH_B",1,At.AddDays(1));
        var restored=Restore(registry);
        var active=Assert.Single(restored.List());
        Assert.Equal("SYNTH_A",active.Id);
        Assert.True(restored.List(true).Single(x=>x.Id=="SYNTH_B").Archived);
        var statement=RacSyntheticStatementImport.Evaluate(Statement(active.Id));
        Assert.True(statement.Reconciled);
        Assert.False(active.TradingAuthorized);
    }

    [Fact]
    public void Mismatched_fixture_balance_does_not_change_catalog_or_other_statement()
    {
        var registry=new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A","A",At);
        registry.Create("SYNTH_B","B",At);
        var before=registry.List().ToArray();
        var bad=RacSyntheticStatementImport.Evaluate(Statement("SYNTH_A",1400));
        var good=RacSyntheticStatementImport.Evaluate(Statement("SYNTH_B"));
        Assert.False(bad.Reconciled);
        Assert.True(good.Reconciled);
        Assert.Equal(before,Restore(registry).List().ToArray());
        Assert.False(bad.CustodyVerified);
    }

    [Fact]
    public void Duplicate_movement_is_rejected_without_mutating_recovered_registry()
    {
        var registry=new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A","A",At);
        var restored=Restore(registry);
        Assert.Throws<ArgumentException>(()=>RacSyntheticStatementImport.Evaluate(Statement("SYNTH_A").Replace("SYNTH_2,","SYNTH_1,")));
        Assert.Single(restored.History("SYNTH_A"));
        Assert.True(RacSyntheticStatementImport.Evaluate(Statement("SYNTH_A")).Reconciled);
    }

    [Fact]
    public void Repeated_fixture_audit_is_deterministic_after_catalog_revision()
    {
        var registry=new RacSyntheticPortfolioRegistry();
        registry.Create("SYNTH_A","A",At);
        var report=RacSyntheticStatementImport.Evaluate(Statement("SYNTH_A"));
        registry.Edit("SYNTH_A",1,"Renamed",At.AddDays(1));
        var restored=Restore(registry);
        var active=Assert.Single(restored.List());
        var repeated=RacSyntheticStatementImport.Evaluate(Statement(active.Id));
        Assert.Equal(report.EvidenceSha256,repeated.EvidenceSha256);
        Assert.Equal(1300,Assert.Single(repeated.Accounts).ExpectedClosingMinorUnits);
        Assert.Equal(2,restored.History(active.Id).Count);
    }
}
