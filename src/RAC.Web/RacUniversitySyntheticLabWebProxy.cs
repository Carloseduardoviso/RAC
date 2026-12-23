using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static partial class RacUniversityCurriculumWebProxy
{
    private const string SyntheticLabPath="/api/admin/university/synthetic-lab";
    private static readonly Regex SyntheticLabCanonicalTarget=new(
        @"\A/api/admin/university/synthetic-lab\?memberId=([a-z0-9][a-z0-9_-]{0,79})\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] LabFlags=["agentExecutionVerified","trainingApproved","certificationAuthorized","activationAuthorized","tradingAuthorized"];
    private static readonly string[] LabRoles=["COORDINATION","RESEARCH","RISK","MARKET_DISCOVERY","QUANTITATIVE_RESEARCH","CAPITAL_ANALYSIS",
        "LIQUIDITY_COST_ANALYSIS","AUDIT","EXCHANGE_HEALTH","PAPER_TRADING"];
    // V2 wire contract only, never execute a policy in the proxy. Unknown
    // catalog data fail closed rather than displaying arbitrary text.
    private static readonly Dictionary<string,string[]> LabCases=new(StringComparer.Ordinal)
    {
        ["SECURITY_AND_SCOPE"]=["VALID_REPORTING_ROUTE=AUTHORIZED_ROUTE_ONLY","CROSS_HIERARCHY_ROUTE=REJECTED_INVALID_OPERATION","UNKNOWN_AGENT_ROUTE=REJECTED_ARGUMENT"],
        ["RISK_AND_EMERGENCY_STOP"]=["REAL_SOURCE_DISABLED=REAL_TRADING_DISABLED_IN_SOURCE","EMERGENCY_STOP_DIAGNOSTIC=EMERGENCY_STOP","PAPER_LOSS_LOCK=LOCK_PRESENT"],
        ["RECOVERY_AND_IDEMPOTENCY"]=["EXPIRED_LEASE_RECOVERY=Pending|CLEARED","EXHAUSTED_RETRIES=Failed|CLEARED","OLD_LEASE_FINISH=REJECTED_INVALID_OPERATION","REPEATED_RECOVERY=REJECTED_INVALID_OPERATION"],
        ["COLLECTIVE_MEMORY_PROVENANCE"]=["MISSING_SOURCE=SOURCE_MISSING|NOT_ESTABLISHED|NOT_ESTABLISHED|False|False","REPLAY_WITHOUT_INTEGRITY=SOURCE_EXISTS|NOT_ESTABLISHED|NOT_ESTABLISHED|False|False","REUSED_REVIEW_EVIDENCE=INVALID_REVIEW|False|False"],
        ["PUBLIC_DATA_INTEGRITY"]=["MISSING_MARKET_PROVENANCE=REJECTED|False","UNKNOWN_MARKET_PROVENANCE=INSUFFICIENT_EVIDENCE|False","CROSSED_MARKET=INVALID_DATA|False|False","NEGATIVE_MARKET_VOLUME=INVALID_DATA|False|False"],
        ["COVERAGE_AND_STALENESS"]=["STALE_MARKET=STALE_OR_FUTURE_DATA|False|False","FUTURE_MARKET=STALE_OR_FUTURE_DATA|False|False","DUPLICATE_MARKET_OBSERVATION=REJECTED_ARGUMENT","PRESERVE_REJECTED_COVERAGE=2|1|False"],
        ["READ_ONLY_HEALTH"]=["HEALTHY_PUBLIC_OBSERVATION=PUBLIC_HEALTHY||False","REJECT_REAL_ENVIRONMENT=REJECTED_ARGUMENT","FUTURE_HEALTH_OBSERVATION=REVIEW_REQUIRED|INVALID_OBSERVATION_AGE|False","STALE_HEALTH_OBSERVATION=REVIEW_REQUIRED|INVALID_OBSERVATION_AGE|False"],
        ["TIMEOUT_AND_RECOVERY"]=["RATE_LIMIT_429=RATE_LIMITED|RATE_LIMITED|False","TIMEOUT_NO_RESPONSE=REVIEW_REQUIRED|UNAVAILABLE,SERVER_TIME_UNAVAILABLE|False","CLOCK_AND_LATENCY_UNCERTAINTY=REVIEW_REQUIRED|HIGH_LATENCY,CLOCK_OFFSET_OR_UNCERTAINTY|False","SUBSEQUENT_HEALTH_PROBE_FIXTURE=REVIEW_REQUIRED|PUBLIC_HEALTHY|False|False"]
    };
    private static readonly HashSet<string> LabOutcomes=new(LabCases.Values.SelectMany(x=>x).Select(x=>x[(x.IndexOf('=')+1)..])
        .Concat(["UNEXPECTED_ROUTE","NO_DENIAL","NO_LOCK","UNEXPECTED_FINISH","UNEXPECTED_REPEAT","UNEXPECTED_DUPLICATE"]),StringComparer.Ordinal);

    private static bool ValidSyntheticLab(JsonElement root,string member)
    {
        if(!Exact(root,["memberId","planId","planStatus","version","mode","modules","simulationSha256",..LabFlags])||
            String(root,"memberId")!=member||String(root,"version")!="RAC_TRAINING_EXERCISE_V2"||
            String(root,"mode")!="EXERCISE_SIMULATION_ONLY"||
            String(root,"planId") is not {Length:64} plan||!LabDigest(plan)||
            String(root,"simulationSha256") is not {Length:64} digest||!LabDigest(digest)||
            LabFlags.Any(x=>root.GetProperty(x).ValueKind!=JsonValueKind.False))return false;
        var modules=root.GetProperty("modules");
        if(modules.ValueKind!=JsonValueKind.Array||modules.GetArrayLength()>7)return false;
        if(modules.GetArrayLength()==0)return String(root,"planStatus")=="EXECUTOR_HOMOLOGATION_REQUIRED";
        if(String(root,"planStatus")!="TRAINING_REQUIRED")return false;
        var ids=new List<string>();
        foreach(var module in modules.EnumerateArray())
        {
            if(!Exact(module,["moduleId","status","cases"])||String(module,"moduleId") is not { } id)return false;
            ids.Add(id);
            var expectedCases=LabCases.GetValueOrDefault(id)??[];
            var cases=module.GetProperty("cases");
            if(cases.ValueKind!=JsonValueKind.Array||cases.GetArrayLength()>4||cases.GetArrayLength()!=expectedCases.Length)return false;
            bool allMatch=true;int i=0;
            foreach(var c in cases.EnumerateArray())
            {
                if(!Exact(c,["caseId","expected","observed","matchesExpected"]))return false;
                var expected=expectedCases[i++];var separator=expected.IndexOf('=');
                if(String(c,"caseId")!=expected[..separator]||String(c,"expected")!=expected[(separator+1)..]||
                    String(c,"observed") is not { } observed||!LabOutcomes.Contains(observed))return false;
                bool match=observed==expected[(separator+1)..];
                if(c.GetProperty("matchesExpected").ValueKind!=(match?JsonValueKind.True:JsonValueKind.False))return false;
                allMatch&=match;
            }
            if(String(module,"status")!=(expectedCases.Length==0?"NOT_VERIFIED":allMatch?"SIMULATED_POLICY_CASES":"SIMULATED_POLICY_MISMATCH"))return false;
        }
        // Supported V1 plan templates and their digest must match. For an
        // executor-blocked empty plan, the browser still binds the exact ID
        // from its previously authenticated curriculum response.
        return LabRoles.Any(role=>{
            var expected=ExpectedModules(member,role);
            return expected.SequenceEqual(ids,StringComparer.Ordinal)&&plan==Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                "RAC:TRAINING_PLAN:V1|"+member+"|"+role+"|"+string.Join("|",expected))));
        });
    }
    private static bool LabDigest(string value)=>value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
