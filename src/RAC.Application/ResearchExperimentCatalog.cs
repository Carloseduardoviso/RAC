using System.Security.Cryptography;
using System.Text;

namespace RAC.Application;

// Inventory of planned research configurations, not executions or permissions.
public static class ResearchExperimentCatalog
{
    public sealed record Entry(string Id,ResearchExperimentPlan.Row Row);
    public sealed record Catalog(int SchemaVersion,string CatalogId,string EngineVersion,string Mode,
        bool Executed,bool TradingAuthorized,IReadOnlyList<Entry> Entries);

    public static Catalog Create(IEnumerable<string>? symbols=null)
    {
        var engine=ResearchEngineCatalog.Current;
        var entries=ResearchExperimentPlan.Build(symbols)
            .Select(row=>new Entry(ResearchExperimentIdentity.Create(row),row))
            .OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        if(entries.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=entries.Length)
            throw new InvalidOperationException("Duplicate experiment identity.");
        var canonical="RAC:EXPERIMENT_CATALOG:V1|"+engine.Id+"|"+string.Join("|",entries.Select(x=>x.Id));
        var id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        return new(1,id,engine.Id,"RESEARCH_ONLY",false,false,Array.AsReadOnly(entries));
    }

    // Verify against the caller's expected universe, not a universe claimed by
    // untrusted imported entries. No catalog is accepted as execution evidence.
    public static bool Verify(Catalog? candidate,IEnumerable<string>? expectedSymbols=null)
    {
        if(candidate is null || candidate.Entries is null ||
            candidate.SchemaVersion!=1 || candidate.Mode!="RESEARCH_ONLY" ||
            candidate.Executed || candidate.TradingAuthorized) return false;
        var expected=Create(expectedSymbols);
        if(candidate.EngineVersion!=expected.EngineVersion ||
            candidate.CatalogId!=expected.CatalogId ||
            candidate.Entries.Count!=expected.Entries.Count) return false;
        return expected.Entries.SequenceEqual(candidate.Entries);
    }
}
