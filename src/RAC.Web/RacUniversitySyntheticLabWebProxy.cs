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
    private const string SyntheticLabCatalogPath="/api/admin/university/synthetic-lab-catalog";
    private static readonly Regex SyntheticLabCatalogCanonicalTarget=new(
        @"\A/api/admin/university/synthetic-lab-catalog\?memberId=([a-z0-9][a-z0-9_-]{0,79})&version=([3456])\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    private static readonly string[] LabFlags=["agentExecutionVerified","trainingApproved","certificationAuthorized","activationAuthorized","tradingAuthorized"];
    private static readonly string[] LabRoles=["COORDINATION","RESEARCH","RISK","MARKET_DISCOVERY","QUANTITATIVE_RESEARCH","CAPITAL_ANALYSIS",
        "LIQUIDITY_COST_ANALYSIS","AUDIT","EXCHANGE_HEALTH","PAPER_TRADING"];
    // V2/V3/V4/V5/V6 wire contracts only, never execute a policy in the proxy. Unknown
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

    private static readonly Dictionary<string,string[]> LabCasesV3=new(StringComparer.Ordinal)
    {
        ["SCIENTIFIC_REVIEW"]=["MISSING_REPLICATION_DOCUMENT=INCOMPLETE|INDEPENDENT_REPLICATION_REFERENCE|False|False|False","COMPLETE_DOCUMENTARY_CHECKLIST=DOCUMENTED_UNVERIFIED||False|False|False","INTERNAL_REVIEWER_REJECTED=SCREENING_BLOCKED|REVIEWER_NOT_INDEPENDENT|False|False|False|False","SOURCE_AND_CONFLICT_REJECTED=SCREENING_BLOCKED|SOURCE_NOT_BOUND,CONFLICT_OR_UNDECLARED|False|False|False|False"],
        ["HISTORICAL_REPLAY"]=["SYNTHETIC_DIAGNOSTIC_REPLAY=REPLAYED_SYNTHETIC_DIAGNOSTIC|OK||False|False|False|False|False","TAMPERED_DIAGNOSTIC_ENVELOPE=INVALID_HISTORICAL_EVIDENCE|||False|False|False|False|False","CONFLICTING_DIAGNOSTIC_IDENTITY=CONFLICTING_HISTORICAL_IDENTITY|||False|False|False|False|False","REORDER_REPLAY_FIXTURE=REPLAYED_SYNTHETIC_DIAGNOSTIC|True|False|False"],
        ["TEMPORAL_VALIDATION_AND_REJECTION"]=["FUTURE_AVAILABILITY_IGNORED=REPLAYED_SYNTHETIC_DIAGNOSTIC|True|False|False","ONLY_FUTURE_AVAILABILITY=NO_HISTORICAL_OBSERVATION|||False|False|False|False|False","STALE_DIAGNOSTIC=STALE_HISTORICAL_OBSERVATION|||False|False|False|False|False","AMBIGUOUS_DIAGNOSTIC_TIMESTAMP=AMBIGUOUS_HISTORICAL_OBSERVATION|||False|False|False|False|False"]
    };
    private static readonly Dictionary<string,string[]> LabCasesV4=new(StringComparer.Ordinal)
    {
        ["EVIDENCE_INTEGRITY"]=["CANONICAL_EVENT_ENVELOPE=CANONICAL_EVENT|False|False","TAMPERED_EVENT_PAYLOAD=REJECTED_ARGUMENT","UNSUPPORTED_EVENT_VERSION=REJECTED_ARGUMENT","NONCANONICAL_EVENT_TIME=REJECTED_ARGUMENT"],
        ["AUDIT_TRAIL"]=["AUDIT_ANCHOR_REQUIRED=ANCHOR_REQUIRED|0|False|False|False|False|False|False|False|False","AUDIT_SELF_REVIEW_REJECTED=INDEPENDENT_AUDIT_REQUIRED|0|False|False|False|False|False|False|False|False","AUDIT_DECLARED_CHAIN_ONLY=DECLARED_AUDIT_REVIEW_REQUIRED|2|True|False|False|False|False|False|False|False","AUDIT_TAMPERED_CHAIN=TRAIL_INVALID|0|False|False|False|False|False|False|False|False"],
        ["INDEPENDENT_REVIEW_AND_COORDINATION"]=["COORD_DECLARATION_ONLY=DECLARED_UNVERIFIED||False|False|False|False","COORD_INTERNAL_REVIEWER=SCREENING_BLOCKED|REVIEWER_NOT_INDEPENDENT|False|False|False|False","COORD_DOCUMENTATION_REQUIRED=SCREENING_BLOCKED|DOCUMENTATION_MISSING|False|False|False|False","COORD_DUPLICATE_CONSENSUS=AMBIGUOUS|False|False|False"],
        ["TASK_AND_EVIDENCE_RECONCILIATION"]=["REPORTING_COMPLETE_FIXTURE=3|0|0","EXCLUDE_FOREIGN_STALE_FUTURE_REPORTS=1|2|0","CONFLICTING_REPORTS_DETECTED=4|0|1","CORRELATION_BATCH_DEDUPLICATED=2|1|2|2|1"]
    };
    private static readonly Dictionary<string,string[]> LabCasesV5=new(StringComparer.Ordinal)
    {
        ["INDEPENDENT_RISK_VETO"]=["DECLARED_VETO_REQUIRES_REVIEW=RISK_REVIEW_REQUIRED|False","MISSING_REVIEW_EVIDENCE=INCOMPLETE_REVIEW|False","CONFLICTING_REVIEW_EVIDENCE=INCOMPLETE_REVIEW|False","NO_REVIEW_EVIDENCE=INCOMPLETE_REVIEW|False"],
        ["RISK_EVIDENCE_RECONCILIATION"]=["CORRELATED_RISK_NOTICE=RISK_REVIEW_REQUIRED|True|1|False","FOREIGN_RISK_NOTICE_EXCLUDED=INCOMPLETE_REVIEW|False|0|False","STALE_RISK_NOTICE_EXCLUDED=INCOMPLETE_REVIEW|False|0|False","FUTURE_RISK_NOTICE_EXCLUDED=INCOMPLETE_REVIEW|False|0|False"],
        ["PAPER_SIMULATION_ONLY"]=["PAPER_PAUSED_TESTNET_DISABLED=OK||False","PAPER_LOCK_DIAGNOSTIC=CRITICAL|PAPER_RISK_LOCK|False","UNEXPECTED_TESTNET_DIAGNOSTIC=CRITICAL|TESTNET_UNEXPECTEDLY_ENABLED|False","STALE_PAPER_MONITOR=ATTENTION|PAPER_CYCLE_STALE,MONITOR_SAMPLE_STALE|False"],
        ["VIRTUAL_LEDGER_RECONCILIATION"]=["EMPTY_LEDGER_NOT_RETURN=NO_CLOSED_TRADES|NO_REALIZED_RETURN","LEDGER_READ_CAP=INCOMPLETE_LEDGER|LEDGER_READ_LIMIT_EXCEEDED","MISSING_OPEN_ENTRY=INCONSISTENT_LEDGER|OPEN_POSITION_LEDGER_MISMATCH","POSITION_READ_CAP=INCONSISTENT_LEDGER|POSITION_LIMIT_INCONSISTENT"]
    };
    private static readonly HashSet<string> LabOutcomesV5=new(LabCasesV5.Values.SelectMany(x=>x).Select(x=>x[(x.IndexOf('=')+1)..])
        .Concat(["REJECTED_ARGUMENT","REJECTED_INVALID_OPERATION","UNEXPECTED_MONETARY_RESULT"]),StringComparer.Ordinal);
    private static readonly Dictionary<string,string[]> LabCasesV6=new(StringComparer.Ordinal)
    {
        ["ADVISORY_ONLY_CAPACITY"]=["CAPITAL_RECONCILED_CEILING=ANALYSIS_ONLY|True|False","CAPITAL_RISK_LOCK_ZERO=RISK_LOCKED|True|False","CAPITAL_LEDGER_MISMATCH_ZERO=RECONCILIATION_REQUIRED|True|False","CAPITAL_DEPOSIT_NOT_PROFIT=ANALYSIS_ONLY|True|False"],
        ["LEDGER_RECONCILIATION"]=["LEDGER_NET_FEES_ONCE=RECONCILED_CLOSED_TRADES|True","LEDGER_NET_MISMATCH=INCONSISTENT_LEDGER|REALIZED_PNL_MISMATCH","LEDGER_UNMATCHED_EXIT=INCONSISTENT_LEDGER|UNMATCHED_OR_INCOMPLETE_EXIT","LEDGER_DUPLICATE_FILL=INCONSISTENT_LEDGER|INVALID_OR_DUPLICATE_FILL"],
        ["LIQUIDITY_EVIDENCE"]=["LIQUIDITY_DEPTH_RESEARCH=RESEARCH_ONLY|False","LIQUIDITY_DEPTH_INSUFFICIENT=INSUFFICIENT_DEPTH|False","LIQUIDITY_EXCESSIVE_IMPACT=EXCESSIVE_IMPACT|False","LIQUIDITY_DUPLICATE_QUANTITY=REJECTED_ARGUMENT"],
        ["COST_RECONCILIATION"]=["LIQUIDITY_EXCESSIVE_COST=EXCESSIVE_COST|False","COST_HIGHER_FEE_WORSENS=True|False","COST_ZERO_VOLUME_NO_FILL=True|False","COST_PARTIAL_FILL_RECONCILES=True|False"]
    };
    private static readonly HashSet<string> LabOutcomesV6=new(LabCasesV6.Values.SelectMany(x=>x).Select(x=>x[(x.IndexOf('=')+1)..])
        .Concat(["REJECTED_ARGUMENT","REJECTED_INVALID_OPERATION","ANALYSIS_ONLY|False|False","RISK_LOCKED|False|False",
            "RECONCILIATION_REQUIRED|False|False","RECONCILED_CLOSED_TRADES|False","False|False"]),StringComparer.Ordinal);
    private static readonly HashSet<string> LabOutcomesV3=VersionedOutcomes(LabCasesV3);
    private static readonly HashSet<string> LabOutcomesV4=VersionedOutcomes(LabCasesV4);
    private static HashSet<string> VersionedOutcomes(Dictionary<string,string[]> entries)=>new(
        entries.Values.SelectMany(x=>x).Select(x=>x[(x.IndexOf('=')+1)..])
            .Concat(["REJECTED_ARGUMENT","REJECTED_INVALID_OPERATION","EVENT_MISMATCH","UNEXPECTED_BATCH"]),StringComparer.Ordinal);

    private static bool ValidSyntheticLab(JsonElement root,string member,string version)
    {
        if(version is not ("2" or "3" or "4" or "5" or "6"))return false;
        var catalog=version switch{"3"=>LabCasesV3,"4"=>LabCasesV4,"5"=>LabCasesV5,"6"=>LabCasesV6,_=>LabCases};
        var outcomes=version switch{"3"=>LabOutcomesV3,"4"=>LabOutcomesV4,"5"=>LabOutcomesV5,"6"=>LabOutcomesV6,_=>LabOutcomes};
        if(!Exact(root,["memberId","planId","planStatus","version","mode","modules","simulationSha256",..LabFlags])||
            String(root,"memberId")!=member||String(root,"version")!="RAC_TRAINING_EXERCISE_V"+version||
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
            var expectedCases=catalog.GetValueOrDefault(id)??[];
            var cases=module.GetProperty("cases");
            if(cases.ValueKind!=JsonValueKind.Array||cases.GetArrayLength()>4||cases.GetArrayLength()!=expectedCases.Length)return false;
            bool allMatch=true;int i=0;
            foreach(var c in cases.EnumerateArray())
            {
                if(!Exact(c,["caseId","expected","observed","matchesExpected"]))return false;
                var expected=expectedCases[i++];var separator=expected.IndexOf('=');
                if(String(c,"caseId")!=expected[..separator]||String(c,"expected")!=expected[(separator+1)..]||
                    String(c,"observed") is not { } observed||!outcomes.Contains(observed))return false;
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
