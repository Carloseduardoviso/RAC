using System.Security.Cryptography;
using System.Text;

namespace RAC.Application;

// A diagnostic queue only. It proposes evidence collection, not parameter changes,
// strategy approval, prediction, financial allocation or order execution.
public static class ResearchHypothesisBacklog
{
    public sealed record Hypothesis(string Id,string Reason,int AffectedConfigurations,
        string Question,string ValidationRequirement)
    {
        public string Status=>"HYPOTHESIS_UNVALIDATED";
        public bool TradingAuthorized=>false;
    }
    public sealed record Backlog(string SourceSha256,int StressConfigurations,int CandidatesForIndependentReview,
        IReadOnlyList<Hypothesis> Hypotheses)
    {
        public string Mode=>"RESEARCH_ONLY";
        public bool TradingAuthorized=>false;
        public bool IndependentValidation=>false;
    }

    public static Backlog Create(string matrixJson,string sourceSha256,IEnumerable<string>? expectedSymbols=null)
    {
        if(matrixJson is null || sourceSha256 is null ||
            sourceSha256.Length!=64 || !sourceSha256.All(Uri.IsHexDigit) ||
            !string.Equals(sourceSha256,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(matrixJson))),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Research matrix source digest mismatch.");
        var source=sourceSha256.ToUpperInvariant();
        var ranked=GabrielStrategyRanking.Rank(GabrielExperimentMatrix.Read(matrixJson,expectedSymbols));
        var candidates=ranked.Count(x=>x.Status=="INDEPENDENT_VALIDATION_REQUIRED");
        var hypotheses=ranked.Where(x=>x.Status!="INDEPENDENT_VALIDATION_REQUIRED")
            .GroupBy(x=>x.Status,StringComparer.Ordinal).OrderBy(x=>x.Key,StringComparer.Ordinal)
            .Select(g=>{
                var protocol=g.Key switch
                {
                    "INSUFFICIENT_TRADES"=>("Is there enough independent evidence to assess sample sufficiency?",
                        "Predeclare sampling window and minimum observations; report inconclusive samples without forcing entries."),
                    "NON_POSITIVE_NET_RETURN"=>("Are exploratory results explained by costs or absence of measurable edge?",
                        "Reconcile historical gross and net results on fixed datasets; retain negative outcomes without tuning retrospectively."),
                    "UNRESOLVED_POSITIONS"=>("Are incomplete outcomes caused by data gaps or unresolved positions?",
                        "Audit data coverage and exit evidence; reject incomplete observations rather than imputing gains."),
                    _=>throw new InvalidDataException("Unrecognized research classification.")
                };
                var id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("RAC:HYPOTHESIS:V1|"+source+"|"+g.Key)));
                return new Hypothesis(id,g.Key,g.Count(),protocol.Item1,protocol.Item2);
            }).ToArray();
        return new(source,ranked.Count,candidates,Array.AsReadOnly(hypotheses));
    }
}
