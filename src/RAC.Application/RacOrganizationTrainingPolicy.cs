using System.Security.Cryptography;
using System.Text;

namespace RAC.Application;

// Individual training requirements and DECLARED evidence assessment. It does
// not authenticate attestations, execute training, activate agents or grant permissions.
public static class RacOrganizationTrainingPolicy
{
    public sealed record Plan(string PlanId,string MemberId,string Role,string Status,IReadOnlyList<string> RequiredModules)
    {
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }
    public sealed record Observation(string ModuleId,string EvidenceSha256,bool Passed,DateTimeOffset ObservedUtc,string PlanId);
    public sealed record Assessment(string Status,int PassedModules,IReadOnlyList<string> MissingModules)
    {
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }
    private static readonly string[] Common=["SECURITY_AND_SCOPE","RISK_AND_EMERGENCY_STOP","RECOVERY_AND_IDEMPOTENCY","COLLECTIVE_MEMORY_PROVENANCE"];
    public static Plan Create(string memberId,string role)
    {
        if(string.IsNullOrEmpty(memberId)||memberId.Length>80||memberId.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))||
            string.IsNullOrEmpty(role)||role.Length>80||role.Any(c=>!(c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_')))
            throw new ArgumentException("Invalid member or training role.");
        var existing=RacOrganization.All.SingleOrDefault(x=>string.Equals(x.Id,memberId,StringComparison.OrdinalIgnoreCase));
        if(existing is not null&&(existing.Id!=memberId||existing.Role!=role))
            throw new ArgumentException("Founding member role mismatch.");
        var specialized=Specialized(role);
        // Only canonical initial leadership identities have an existing executor.
        if(existing is null&&RacOrganization.Leaders.Any(x=>x.Role==role))specialized=[];
        var modules=specialized.Length==0?Array.Empty<string>():Common.Concat(specialized).ToArray();
        var id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("RAC:TRAINING_PLAN:V1|"+memberId+"|"+role+"|"+string.Join("|",modules))));
        return new(id,memberId,role,modules.Length==0?"EXECUTOR_HOMOLOGATION_REQUIRED":"TRAINING_REQUIRED",Array.AsReadOnly(modules));
    }

    private static string[] Specialized(string role)=>role switch
        {
            "COORDINATION"=>new[]{"INDEPENDENT_REVIEW_AND_COORDINATION","TASK_AND_EVIDENCE_RECONCILIATION"},
            "RESEARCH"=>new[]{"SCIENTIFIC_REVIEW","HISTORICAL_REPLAY"},
            "RISK"=>new[]{"INDEPENDENT_RISK_VETO","RISK_EVIDENCE_RECONCILIATION"},
            "MARKET_DISCOVERY"=>new[]{"PUBLIC_DATA_INTEGRITY","COVERAGE_AND_STALENESS"},
            "QUANTITATIVE_RESEARCH"=>new[]{"HISTORICAL_REPLAY","TEMPORAL_VALIDATION_AND_REJECTION"},
            "CAPITAL_ANALYSIS"=>new[]{"ADVISORY_ONLY_CAPACITY","LEDGER_RECONCILIATION"},
            "LIQUIDITY_COST_ANALYSIS"=>new[]{"LIQUIDITY_EVIDENCE","COST_RECONCILIATION"},
            "AUDIT"=>new[]{"EVIDENCE_INTEGRITY","AUDIT_TRAIL"},
            "EXCHANGE_HEALTH"=>new[]{"READ_ONLY_HEALTH","TIMEOUT_AND_RECOVERY"},
            "PAPER_TRADING"=>new[]{"HISTORICAL_REPLAY","PAPER_SIMULATION_ONLY","VIRTUAL_LEDGER_RECONCILIATION"},
            _=>Array.Empty<string>()
        };
    // Role template only: no member identity, plan digest or competence claim.
    public static IReadOnlyList<string> DescribeSpecialistModules(string role)
    {
        if(!RacOrganization.Specialists.Any(x=>x.Role==role))
            throw new ArgumentException("Unknown specialist role.",nameof(role));
        return Array.AsReadOnly(Common.Concat(Specialized(role)).ToArray());
    }

    public static Assessment Assess(Plan plan,IReadOnlyList<Observation> observations,DateTimeOffset now)
    {
        if(plan is null||plan.RequiredModules is null)return new("INVALID_PLAN",0,[]);
        Plan expected;
        try{expected=Create(plan.MemberId,plan.Role);}
        catch(ArgumentException){return new("INVALID_PLAN",0,[]);}
        if(plan.PlanId!=expected.PlanId||plan.Status!=expected.Status||!expected.RequiredModules.SequenceEqual(plan.RequiredModules))
            return new("INVALID_PLAN",0,[]);
        if(observations is null||observations.Count>expected.RequiredModules.Count||
           observations.Any(o=>o is null||o.PlanId!=plan.PlanId||!expected.RequiredModules.Contains(o.ModuleId,StringComparer.Ordinal)||
             o.EvidenceSha256 is null||o.EvidenceSha256.Length!=64||!o.EvidenceSha256.All(Uri.IsHexDigit)||
             o.ObservedUtc==DateTimeOffset.MinValue||o.ObservedUtc>now)||
           observations.Select(o=>o.ModuleId).Distinct(StringComparer.Ordinal).Count()!=observations.Count||
           observations.Select(o=>o.EvidenceSha256).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=observations.Count)
            return new("INVALID_EVIDENCE",0,[]);
        if(expected.RequiredModules.Count==0)return new("EXECUTOR_HOMOLOGATION_REQUIRED",0,[]);
        var passed=observations.Where(o=>o.Passed).Select(o=>o.ModuleId).ToHashSet(StringComparer.Ordinal);
        var missing=expected.RequiredModules.Where(m=>!passed.Contains(m)).ToArray();
        var status=observations.Any(o=>!o.Passed)?"RETRAINING_REQUIRED":missing.Length>0?"TRAINING_INCOMPLETE":"INDEPENDENT_REVIEW_REQUIRED";
        return new(status,passed.Count,Array.AsReadOnly(missing));
    }
}
