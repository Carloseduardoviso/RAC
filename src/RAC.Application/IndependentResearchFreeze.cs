using System.Security.Cryptography;
using System.Text;
namespace RAC.Application;

// Research-only identity; a digest alone does not prove the time of registration.
public static class IndependentResearchFreeze
{
    public static readonly DateTimeOffset ValidationStart=new(2026,12,1,0,0,0,TimeSpan.Zero);
    public static string Create(ResearchExperimentPlan.Row row,string engineVersion,string historicalManifestId,DateTimeOffset frozenAt)
    {
        return Create(row,engineVersion,historicalManifestId,frozenAt,IndependentResearchWindow.V1);
    }
    public static string Create(ResearchExperimentPlan.Row row,string engineVersion,string historicalManifestId,DateTimeOffset frozenAt,IndependentResearchWindow window)
    {
        if(window != IndependentResearchWindow.V1 && window != IndependentResearchWindow.V2)
            throw new ArgumentException("Unknown research window.",nameof(window));
        ResearchEngineCatalog.Resolve(engineVersion);
        if(!window.CanFreeze(frozenAt))
            throw new ArgumentException("Freeze must precede independent validation.",nameof(frozenAt));
        if(historicalManifestId is null || historicalManifestId.Length!=64 || !historicalManifestId.All(Uri.IsHexDigit))
            throw new ArgumentException("Invalid historical manifest.",nameof(historicalManifestId));
        var configuration=ResearchExperimentIdentity.Create(row);
        var canonical=FormattableString.Invariant($"RAC:FREEZE:{window.Version}|{configuration}|{engineVersion}|{historicalManifestId.ToUpperInvariant()}|{frozenAt.UtcDateTime:O}|{window.Start:yyyy-MM-dd}|{window.End:yyyy-MM-dd}|RESEARCH_ONLY");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
