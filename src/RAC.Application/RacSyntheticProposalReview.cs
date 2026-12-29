using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Descriptive review of fictional proposals and declared repeated observations.
/// No experiment execution, ranking, approval, decision or operational action.</summary>
public static class RacSyntheticProposalReview
{
    public enum RiskLabel { Unknown,Low,Medium,High }
    public sealed record Observation(string Id,decimal Value);
    public sealed record Proposal(string Id,long CostCents,long? BenefitCents,RiskLabel DeclaredRisk,
        string ProtocolId,decimal Tolerance,IReadOnlyList<Observation> Observations);
    public sealed record Row(string Id,long CostCents,long? BenefitCents,RiskLabel DeclaredRisk,
        string ProtocolId,decimal Tolerance,int ObservationCount,decimal? ObservationRange,string Consistency)
    {
        public long? DeclaredNetBenefitCents=>BenefitCents-CostCents;
    }
    public sealed record Report(IReadOnlyList<Row> Rows,string EvidenceSha256)
    {
        public bool ExperimentExecuted=>false;
        public bool DecisionAuthorized=>false;
    }
    public static Report Review(string mode,IReadOnlyList<Proposal> proposals)
    {
        if(mode!="SYNTHETIC_ONLY"||proposals is null||proposals.Count is <1 or >100)
            throw new ArgumentException("Bounded fictional proposal declarations required.");
        var input=proposals.ToArray();
        if(input.Any(p=>p is null||!DemoId(p.Id)||!DemoId(p.ProtocolId)||!Enum.IsDefined(p.DeclaredRisk)||
            p.CostCents is <0 or >1000000000000L||p.BenefitCents is <0 or >1000000000000L||
            p.Tolerance is <0m or >1000000000m||p.Observations is null||p.Observations.Count>100)||
            input.Select(p=>p.Id).Distinct(StringComparer.Ordinal).Count()!=input.Length)
            throw new ArgumentException("Invalid or duplicate fictional proposal.");
        var ordered=input.OrderBy(p=>p.Id,StringComparer.Ordinal).Select(p=>
        {
            var observations=p.Observations.ToArray();
            if(observations.Any(o=>o is null||!DemoId(o.Id)||o.Value is < -1000000000m or >1000000000m)||
                observations.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()!=observations.Length)
                throw new ArgumentException("Invalid or duplicate fictional observation.");
            return p with{Observations=Array.AsReadOnly(observations.OrderBy(o=>o.Id,StringComparer.Ordinal).ToArray())};
        }).ToArray();
        var rows=ordered.Select(p=>
        {
            decimal? range=p.Observations.Count>=2?p.Observations.Max(o=>o.Value)-p.Observations.Min(o=>o.Value):null;
            string consistency=range is null?"INSUFFICIENT_OBSERVATIONS":
                range<=p.Tolerance?"WITHIN_DECLARED_TOLERANCE":"OUTSIDE_DECLARED_TOLERANCE";
            return new Row(p.Id,p.CostCents,p.BenefitCents,p.DeclaredRisk,p.ProtocolId,p.Tolerance,
                p.Observations.Count,range,consistency);
        }).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_PROPOSAL_REVIEW_V1",Proposals=ordered})));
        return new(Array.AsReadOnly(rows),digest);
    }
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
