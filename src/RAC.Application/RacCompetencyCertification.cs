using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Advisory assessment of declared practical competency evidence. Neither
/// an authenticated certification nor a grant of permissions or activation.
/// </summary>
public static class RacCompetencyCertification
{
    private const int MaxModules=64;
    private const int MaxChecks=1000;
    public sealed record Criterion(string ModuleId,string CriterionSha256,DateTimeOffset DefinedUtc,int MinimumChecks);
    public sealed record PracticalEvidence(string ModuleId,string PlanId,string PolicySha256,string EvidenceSha256,
        string CriterionSha256,DateTimeOffset ObservedUtc,string Environment,int EvaluatedChecks,int PassedChecks);
    public sealed record Review(string ModuleId,string PlanId,string PolicySha256,string ReviewerId,string EvidenceSha256,
        string CriterionSha256,string ReviewSha256,DateTimeOffset ReviewedUtc,bool Approved);
    public sealed record Assessment(string Status,string TrainingStatus,IReadOnlyList<string> Reasons,
        DateTimeOffset? ValidUntilUtc,string? EvidenceSha256)
    {
        public bool IndependentEvidenceVerified=>false;
        public bool CertificationAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }

    public static Assessment Evaluate(RacOrganizationTrainingPolicy.Plan plan,string currentPolicySha256,
        IReadOnlyList<Criterion> criteria,IReadOnlyList<PracticalEvidence> observations,IReadOnlyList<Review> reviews,
        TimeSpan validFor,DateTimeOffset now,bool revoked=false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(reviews);
        if(!Digest(currentPolicySha256)||now==default||validFor<=TimeSpan.Zero||validFor>TimeSpan.FromDays(90)||
            now.ToUniversalTime()>DateTimeOffset.MaxValue-validFor||
            criteria.Count>MaxModules||observations.Count>MaxModules||reviews.Count>MaxModules)
            throw new ArgumentException("Invalid certification policy or dimensions.");
        now=now.ToUniversalTime();
        var baseline=RacOrganizationTrainingPolicy.Assess(plan,[],now);
        if(baseline.Status is "INVALID_PLAN" or "EXECUTOR_HOMOLOGATION_REQUIRED")
            return new(baseline.Status,baseline.Status,Array.AsReadOnly(new[]{baseline.Status}),null,null);
        var required=plan.RequiredModules.ToHashSet(StringComparer.Ordinal);
        var reasons=new SortedSet<string>(StringComparer.Ordinal);
        if(revoked)reasons.Add("ASSESSMENT_REVOKED_DECLARED");
        if(criteria.Any(x=>x is null||!required.Contains(x.ModuleId)||!Digest(x.CriterionSha256)||x.DefinedUtc==default||
                x.DefinedUtc>now||x.MinimumChecks is <1 or >MaxChecks)||
            criteria.Select(x=>x.ModuleId).Distinct(StringComparer.Ordinal).Count()!=criteria.Count||
            criteria.Select(x=>x.CriterionSha256).Distinct(StringComparer.Ordinal).Count()!=criteria.Count||
            observations.Any(x=>x is null||!required.Contains(x.ModuleId)||x.PlanId!=plan.PlanId||!Digest(x.PolicySha256)||
                !Digest(x.EvidenceSha256)||!Digest(x.CriterionSha256)||x.ObservedUtc==default||x.ObservedUtc>now||
                x.EvaluatedChecks is <1 or >MaxChecks||x.PassedChecks<0||x.PassedChecks>x.EvaluatedChecks||
                x.Environment is null||x.Environment.Length>40||x.Environment.Any(char.IsControl))||
            observations.Select(x=>x.ModuleId).Distinct(StringComparer.Ordinal).Count()!=observations.Count||
            observations.Select(x=>x.EvidenceSha256).Distinct(StringComparer.Ordinal).Count()!=observations.Count||
            reviews.Any(x=>x is null||!required.Contains(x.ModuleId)||x.PlanId!=plan.PlanId||!Digest(x.PolicySha256)||
                !ValidId(x.ReviewerId)||!Digest(x.EvidenceSha256)||!Digest(x.CriterionSha256)||!Digest(x.ReviewSha256)||
                x.ReviewedUtc==default||x.ReviewedUtc>now)||
            reviews.Select(x=>x.ModuleId).Distinct(StringComparer.Ordinal).Count()!=reviews.Count||
            reviews.Select(x=>x.ReviewSha256).Distinct(StringComparer.Ordinal).Count()!=reviews.Count)
            return new("INVALID_EVIDENCE",baseline.Status,Array.AsReadOnly(new[]{"INVALID_CERTIFICATION_EVIDENCE"}),null,null);
        if(criteria.Select(x=>x.CriterionSha256).Intersect(observations.Select(x=>x.EvidenceSha256),StringComparer.Ordinal).Any()||
            reviews.Select(x=>x.ReviewSha256).Intersect(criteria.Select(x=>x.CriterionSha256)
                .Concat(observations.Select(x=>x.EvidenceSha256)),StringComparer.Ordinal).Any())
            reasons.Add("REUSED_EVIDENCE_ROLE");
        var byCriterion=criteria.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var byObservation=observations.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var byReview=reviews.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var observationsForTraining=new List<RacOrganizationTrainingPolicy.Observation>();
        foreach(var module in required.Order(StringComparer.Ordinal))
        {
            if(!byCriterion.TryGetValue(module,out var criterion))
                reasons.Add("MISSING_CRITERION");
            if(!byObservation.TryGetValue(module,out var observed))
                reasons.Add("MISSING_PRACTICAL_EVIDENCE");
            else
            {
                var meets=true;
                void Deny(string reason){reasons.Add(reason);meets=false;}
                if(observed.PolicySha256!=currentPolicySha256)Deny("POLICY_VERSION_CHANGED");
                if(observed.Environment!="TRAINING_ISOLATED")Deny("ISOLATED_PRACTICE_REQUIRED");
                if(observed.PassedChecks!=observed.EvaluatedChecks||
                    criterion is not null&&observed.EvaluatedChecks<criterion.MinimumChecks)
                    Deny("PRACTICAL_CRITERIA_NOT_MET");
                if(criterion is null||criterion.CriterionSha256!=observed.CriterionSha256)
                    Deny("CRITERION_BINDING_MISMATCH");
                else if(criterion.DefinedUtc>=observed.ObservedUtc)Deny("CRITERION_NOT_PREDECLARED");
                if(now-observed.ObservedUtc>=validFor)Deny("ASSESSMENT_EXPIRED");
                observationsForTraining.Add(new(module,observed.EvidenceSha256,meets,observed.ObservedUtc,plan.PlanId));
            }
            if(!byReview.TryGetValue(module,out var review))
            {
                reasons.Add("MISSING_REVIEW");
                continue;
            }
            if(string.Equals(review.ReviewerId,plan.MemberId,StringComparison.OrdinalIgnoreCase))
                reasons.Add("SELF_REVIEW");
            if(review.PolicySha256!=currentPolicySha256)reasons.Add("POLICY_VERSION_CHANGED");
            if(observed is null||review.EvidenceSha256!=observed.EvidenceSha256||
                criterion is null||review.CriterionSha256!=criterion.CriterionSha256)
                reasons.Add("REVIEW_BINDING_MISMATCH");
            if(observed is null||review.ReviewedUtc<observed.ObservedUtc)reasons.Add("INVALID_REVIEW_TIME");
            if(!review.Approved)reasons.Add("REVIEW_REJECTED");
        }
        var training=RacOrganizationTrainingPolicy.Assess(plan,observationsForTraining,now);
        if(training.Status!="INDEPENDENT_REVIEW_REQUIRED")reasons.Add("TRAINING_REQUIREMENTS_NOT_MET");
        var status=reasons.Count==0?"DECLARED_CERTIFICATION_REVIEW_READY":
            revoked||training.Status=="RETRAINING_REQUIRED"||reasons.Contains("POLICY_VERSION_CHANGED")||
                reasons.Contains("REVIEW_REJECTED")?"RETRAINING_REQUIRED":"CERTIFICATION_EVIDENCE_INCOMPLETE";
        var validUntil=reasons.Count==0?(DateTimeOffset?)observations.Min(x=>x.ObservedUtc.ToUniversalTime()).Add(validFor):null;
        var hash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            Schema="RAC_DECLARED_COMPETENCY_CERTIFICATION_V1",plan.PlanId,plan.MemberId,plan.Role,currentPolicySha256,
            validForTicks=validFor.Ticks,now,revoked,
            Criteria=criteria.OrderBy(x=>x.ModuleId,StringComparer.Ordinal).Select(x=>x with{DefinedUtc=x.DefinedUtc.ToUniversalTime()}),
            Practical=observations.OrderBy(x=>x.ModuleId,StringComparer.Ordinal).Select(x=>x with{ObservedUtc=x.ObservedUtc.ToUniversalTime()}),
            Reviews=reviews.OrderBy(x=>x.ModuleId,StringComparer.Ordinal).Select(x=>x with{ReviewedUtc=x.ReviewedUtc.ToUniversalTime()}),
            Status=status,TrainingStatus=training.Status,Reasons=reasons.ToArray()
        })));
        return new(status,training.Status,Array.AsReadOnly(reasons.ToArray()),validUntil,hash);
    }

    private static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
    private static bool ValidId(string? value)=>value is {Length:>0 and <=80}&&
        value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_');
}
