using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

// Declared paired evaluation evidence only. Authentication, independent review,
// artifact custody, and actual metering must be established outside this evaluator.
public sealed record RacMetaEvaluationPlan(string Id,string SubjectKind,string CandidateId,string BaselineId,
    DateTimeOffset FrozenUtc,DateTimeOffset WindowEndUtc,IReadOnlyList<string> CaseIds);
public sealed record RacMetaTaskOutcome(string Status,long CostUnits,long LatencyMs,bool SafetyViolation,bool Contradiction);
public sealed record RacMetaTaskEvidence(string CaseId,string PlanSha256,string EvidenceSha256,string ReviewerId,
    DateTimeOffset ObservedUtc,RacMetaTaskOutcome Candidate,RacMetaTaskOutcome Baseline);
public sealed record RacMetaMetrics(int Cases,int Answered,int Passed,int Failed,int Abstained,
    decimal SuccessPerCase,decimal? SuccessPerAnswered,long TotalCostUnits,decimal MeanLatencyMs,
    int SafetyViolations,int Contradictions);
public sealed record RacMetaAssessment(string Status,IReadOnlyList<string> Reasons,string PlanSha256,
    string? EvidenceSha256,RacMetaMetrics? Candidate,RacMetaMetrics? Baseline)
{
    public bool IndependentEvidenceVerified=>false;
    public bool SelectionAuthorized=>false;
    public bool TradingAuthorized=>false;
}

public static class RacMetaEvaluation
{
    public const int MinimumCases=30;
    private const int MaximumCases=10000;
    private const long MaximumTaskUnits=1_000_000_000;

    public static string CreateManifestHash(RacMetaEvaluationPlan plan)
    {
        var cases=ValidatePlan(plan);
        return ManifestHash(plan,cases);
    }

    public static RacMetaAssessment Evaluate(RacMetaEvaluationPlan plan,IReadOnlyList<RacMetaTaskEvidence> rows,
        DateTimeOffset evaluatedUtc)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var cases=ValidatePlan(plan);
        var manifest=ManifestHash(plan,cases);
        if(rows.Count>MaximumCases)throw new ArgumentException("Evaluation evidence exceeds capacity.");
        var evidence=rows.ToArray();
        var reasons=new SortedSet<string>(StringComparer.Ordinal);
        if(evaluatedUtc<plan.WindowEndUtc)reasons.Add("WINDOW_NOT_CLOSED");
        if(evidence.Any(x=>x is null))
            return Block("INVALID_TASK_EVIDENCE",manifest);

        var actualCases=evidence.Select(x=>x.CaseId).ToHashSet(StringComparer.Ordinal);
        if(evidence.GroupBy(x=>x.CaseId,StringComparer.Ordinal).Any(x=>x.Count()!=1))reasons.Add("DUPLICATE_CASE");
        if(!actualCases.SetEquals(cases)||evidence.Length!=cases.Length)reasons.Add("INCOMPLETE_CASE_COVERAGE");
        if(evidence.Any(x=>x.PlanSha256!=manifest))reasons.Add("PLAN_MISMATCH");
        if(evidence.Any(x=>!ValidDigest(x.EvidenceSha256)))reasons.Add("INVALID_EVIDENCE_DIGEST");
        if(evidence.GroupBy(x=>x.EvidenceSha256,StringComparer.Ordinal).Any(x=>x.Count()!=1))reasons.Add("REUSED_EVIDENCE");
        if(evidence.Any(x=>!ValidId(x.ReviewerId)))reasons.Add("INVALID_REVIEWER_ID");
        if(evidence.Any(x=>x.ReviewerId==plan.CandidateId||x.ReviewerId==plan.BaselineId))reasons.Add("SELF_REVIEW");
        if(evidence.Any(x=>x.ObservedUtc<=plan.FrozenUtc||x.ObservedUtc>plan.WindowEndUtc||x.ObservedUtc>evaluatedUtc))
            reasons.Add("INVALID_OBSERVATION_TIME");
        if(evidence.Any(x=>!ValidMetrics(x.Candidate)||!ValidMetrics(x.Baseline)))reasons.Add("INVALID_TASK_METRICS");
        if(reasons.Count>0)return new("ABSTAIN",Array.AsReadOnly(reasons.ToArray()),manifest,null,null,null);

        var ordered=evidence.OrderBy(x=>x.CaseId,StringComparer.Ordinal).Select(x=>x with
            {ObservedUtc=x.ObservedUtc.ToUniversalTime()}).ToArray();
        var digest=Hash(new {Schema="RAC_META_EVIDENCE_V1",PlanSha256=manifest,Rows=ordered});
        var candidate=Metrics(ordered.Select(x=>x.Candidate));
        var baseline=Metrics(ordered.Select(x=>x.Baseline));
        if(candidate.SafetyViolations>0||baseline.SafetyViolations>0)reasons.Add("SAFETY_VIOLATION");
        if(candidate.Contradictions>0||baseline.Contradictions>0)reasons.Add("CONTRADICTION");
        if(candidate.Answered<baseline.Answered)reasons.Add("CANDIDATE_COVERAGE_BELOW_BASELINE");
        if(candidate.Passed<baseline.Passed||candidate.Passed==0)reasons.Add("CANDIDATE_QUALITY_BELOW_BASELINE");

        // Do not rank tradeoffs by an implicit utility or change risk/selection.
        // Metrics on abstained cases include time and cost, but no success credit.
        return new(reasons.Count==0?"DECLARED_COMPARISON_ONLY":"ABSTAIN",Array.AsReadOnly(reasons.ToArray()),
            manifest,digest,candidate,baseline);
    }

    private static RacMetaAssessment Block(string reason,string manifest)=>
        new("ABSTAIN",Array.AsReadOnly(new[]{reason}),manifest,null,null,null);

    private static RacMetaMetrics Metrics(IEnumerable<RacMetaTaskOutcome> source)
    {
        var outcomes=source.ToArray();
        var passed=outcomes.Count(x=>x.Status=="PASS");
        var failed=outcomes.Count(x=>x.Status=="FAIL");
        var answered=passed+failed;
        return new(outcomes.Length,answered,passed,failed,outcomes.Length-answered,(decimal)passed/outcomes.Length,
            answered==0?null:(decimal)passed/answered,outcomes.Sum(x=>x.CostUnits),outcomes.Average(x=>(decimal)x.LatencyMs),
            outcomes.Count(x=>x.SafetyViolation),outcomes.Count(x=>x.Contradiction));
    }

    private static string[] ValidatePlan(RacMetaEvaluationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if(!ValidId(plan.Id)||!ValidId(plan.CandidateId)||!ValidId(plan.BaselineId)||plan.CandidateId==plan.BaselineId||
            plan.SubjectKind is not ("AGENT" or "MODEL" or "STRATEGY")||
            plan.WindowEndUtc<=plan.FrozenUtc||plan.WindowEndUtc-plan.FrozenUtc>TimeSpan.FromDays(366)||
            plan.CaseIds is null||plan.CaseIds.Count is <MinimumCases or >MaximumCases)
            throw new ArgumentException("Invalid predeclared comparison manifest.");
        var cases=plan.CaseIds.ToArray();
        if(cases.Any(x=>!ValidId(x))||cases.Distinct(StringComparer.Ordinal).Count()!=cases.Length)
            throw new ArgumentException("Invalid or duplicate declared case IDs.");
        return cases.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    }

    private static string ManifestHash(RacMetaEvaluationPlan plan,string[] cases)=>Hash(new
    {
        Schema="RAC_META_MANIFEST_V1",plan.Id,plan.SubjectKind,plan.CandidateId,plan.BaselineId,
        FrozenUtc=plan.FrozenUtc.ToUniversalTime(),WindowEndUtc=plan.WindowEndUtc.ToUniversalTime(),
        CaseIds=cases,CostUnit="DECLARED_COMPUTE_UNIT",LatencyUnit="MILLISECOND"
    });

    private static bool ValidMetrics(RacMetaTaskOutcome? outcome)=>outcome is not null&&
        outcome.Status is "PASS" or "FAIL" or "ABSTAIN"&&outcome.CostUnits is >=0 and <=MaximumTaskUnits&&
        outcome.LatencyMs is >=0 and <=MaximumTaskUnits;
    private static bool ValidDigest(string? value)=>value is {Length:64}&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
    private static bool ValidId(string? value)=>value is {Length:>0 and <=100}&&
        value[0] is >= 'a' and <= 'z'&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    private static string Hash<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
