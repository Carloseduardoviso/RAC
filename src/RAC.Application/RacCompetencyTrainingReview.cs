namespace RAC.Application;

/// <summary>
/// Composes the canonical curriculum, deterministic exercise catalog, declared
/// competency evidence and a preassigned reviewer roster. No authentication or
/// permission grant; synthetic exercises must never become practical evidence.
/// </summary>
public static class RacCompetencyTrainingReview
{
    private const int MaxRoster=1000;
    private const int MaxModules=64;
    public sealed record RegistryMember(string MemberId,string Role,string? ReportsTo,string State);
    public sealed record Nomination(string ModuleId,string PlanId,string PolicySha256,string CriterionSha256,
        string ReviewerId,string ReviewerRole,DateTimeOffset DefinedUtc,string NominationSha256);
    public sealed record ModuleGap(string ModuleId,int MinimumCatalogCases,IReadOnlyList<string> Reasons);
    public sealed record Report(string Status,string CertificationAssessmentStatus,IReadOnlyList<ModuleGap> Modules,
        DateTimeOffset? DeclaredReviewValidUntilUtc)
    {
        public bool PracticeVerified=>false;
        public bool IndependentReviewVerified=>false;
        public bool CertificationAuthorized=>false;
        public bool CareerAuthorized=>false;
        public bool ActivationAuthorized=>false;
        public bool TradingAuthorized=>false;
    }
    private sealed record Catalog(IReadOnlyList<RacOrganizationTrainingExercise.Module> Modules,
        string InputSha256,string ResultSha256,string EvidenceSha256);

    public static Report Evaluate(RacOrganizationTrainingPolicy.Plan plan,string currentPolicySha256,
        IReadOnlyList<RegistryMember> roster,IReadOnlyList<RacCompetencyCertification.Criterion> criteria,
        IReadOnlyList<RacCompetencyCertification.PracticalEvidence> observations,
        IReadOnlyList<RacCompetencyCertification.Review> reviews,IReadOnlyList<Nomination> nominations,
        TimeSpan validFor,DateTimeOffset now,bool revoked=false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(nominations);
        var assessment=RacCompetencyCertification.Evaluate(plan,currentPolicySha256,criteria,observations,reviews,validFor,now,revoked);
        Report Invalid()=>new("INVALID_REVIEW_INPUT",assessment.Status,Array.Empty<ModuleGap>(),null);
        if(assessment.Status is "INVALID_PLAN" or "INVALID_EVIDENCE" or "EXECUTOR_HOMOLOGATION_REQUIRED"||
            roster.Count>MaxRoster||nominations.Count>MaxModules||
            roster.Any(x=>x is null||!ValidId(x.MemberId)||!ValidRole(x.Role)||
                x.ReportsTo is not null&&!ValidId(x.ReportsTo)||x.State is not ("REGISTERED" or "ACTIVE" or "SUSPENDED" or "RETIRED"))||
            roster.Select(x=>x.MemberId).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=roster.Count||
            nominations.Any(n=>n is null||!plan.RequiredModules.Contains(n.ModuleId,StringComparer.Ordinal)||
                !Digest(n.PlanId)||!Digest(n.PolicySha256)||!Digest(n.CriterionSha256)||!Digest(n.NominationSha256)||
                !ValidId(n.ReviewerId)||!ValidRole(n.ReviewerRole)||n.DefinedUtc==default)||
            nominations.Select(n=>n.ModuleId).Distinct(StringComparer.Ordinal).Count()!=nominations.Count||
            nominations.Select(n=>n.NominationSha256).Distinct(StringComparer.Ordinal).Count()!=nominations.Count)
            return Invalid();

        // Use canonical reporting-graph validation; roster identity/state are still declarations.
        try{RacOrganizationHierarchy.Validate(roster.Select(x=>new RacOrganization.Agent(x.MemberId,x.MemberId,x.Role,x.ReportsTo)));}
        catch(ArgumentException){return Invalid();}
        var members=roster.ToDictionary(x=>x.MemberId,StringComparer.Ordinal);
        if(!members.TryGetValue(plan.MemberId,out var candidate)||candidate.Role!=plan.Role||
            candidate.State is not ("REGISTERED" or "ACTIVE"))
            return Invalid();

        // No lab execution or SQL. Replay only bounded pure immutable policy cases,
        // rejecting their aggregate digests if presented as practical evidence.
        var catalogs=RunCatalogs(plan);
        var catalogDetails=DescribeCatalog(plan,catalogs).ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var simulationHashes=KnownSimulationHashes(catalogs);
        var otherHashes=criteria.Select(x=>x.CriterionSha256).Concat(observations.Select(x=>x.EvidenceSha256))
            .Concat(reviews.Select(x=>x.ReviewSha256)).ToHashSet(StringComparer.Ordinal);
        if(nominations.Any(n=>otherHashes.Contains(n.NominationSha256)||simulationHashes.Contains(n.NominationSha256)))
            return Invalid();

        var byCriterion=criteria.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var byObservation=observations.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var byReview=reviews.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var byNomination=nominations.ToDictionary(x=>x.ModuleId,StringComparer.Ordinal);
        var gaps=new List<ModuleGap>();
        foreach(var module in plan.RequiredModules)
        {
            var description=catalogDetails[module];
            var floor=description.MinimumCatalogCases;
            var reasons=new SortedSet<string>(StringComparer.Ordinal);
            if(floor==0)reasons.Add("PRACTICAL_RUBRIC_NOT_COVERED");
            if(description.CatalogStatus=="POLICY_EXERCISE_MISMATCH")reasons.Add("POLICY_EXERCISE_MISMATCH");
            if(!byCriterion.TryGetValue(module,out var criterion))reasons.Add("MISSING_CRITERION");
            else if(criterion.MinimumChecks<floor)reasons.Add("CRITERION_BELOW_CATALOG_FLOOR");
            if(!byObservation.TryGetValue(module,out var observation))reasons.Add("MISSING_PRACTICAL_EVIDENCE");
            else
            {
                if(simulationHashes.Contains(observation.EvidenceSha256))reasons.Add("KNOWN_SIMULATION_ARTIFACT");
                if(observation.PolicySha256!=currentPolicySha256)reasons.Add("POLICY_VERSION_CHANGED");
                if(observation.Environment!="TRAINING_ISOLATED"||observation.PassedChecks!=observation.EvaluatedChecks||
                    criterion is not null&&observation.EvaluatedChecks<criterion.MinimumChecks)
                    reasons.Add("PRACTICAL_CRITERIA_NOT_MET");
                if(criterion is null||criterion.CriterionSha256!=observation.CriterionSha256||
                    criterion.DefinedUtc>=observation.ObservedUtc)
                    reasons.Add("CRITERION_BINDING_MISMATCH");
                if(now-observation.ObservedUtc>=validFor)reasons.Add("ASSESSMENT_EXPIRED");
            }
            if(!byReview.TryGetValue(module,out var review))reasons.Add("MISSING_REVIEW");
            else if(!review.Approved||observation is null||review.EvidenceSha256!=observation.EvidenceSha256||
                review.ReviewedUtc<observation.ObservedUtc||review.PolicySha256!=currentPolicySha256||
                criterion is null||review.CriterionSha256!=criterion.CriterionSha256)
                reasons.Add("REVIEW_NOT_ACCEPTABLE");
            if(!byNomination.TryGetValue(module,out var nomination))reasons.Add("MISSING_REVIEW_ASSIGNMENT");
            else
            {
                if(nomination.PlanId!=plan.PlanId||nomination.PolicySha256!=currentPolicySha256||
                    criterion is null||nomination.CriterionSha256!=criterion.CriterionSha256||
                    review is null||nomination.ReviewerId!=review.ReviewerId)
                    reasons.Add("REVIEW_ASSIGNMENT_BINDING_MISMATCH");
                if(nomination.DefinedUtc>now||observation is null||nomination.DefinedUtc>=observation.ObservedUtc||
                    criterion is not null&&nomination.DefinedUtc<criterion.DefinedUtc)
                    reasons.Add("REVIEW_ASSIGNMENT_NOT_PREDECLARED");
                if(!members.TryGetValue(nomination.ReviewerId,out var reviewer)||reviewer.State!="ACTIVE")
                    reasons.Add("REVIEWER_NOT_ACTIVE");
                if(reviewer is not null)
                {
                    if(reviewer.Role!=nomination.ReviewerRole)reasons.Add("REVIEWER_ROLE_MISMATCH");
                    // This is a conservative documentary conflict check, not proof
                    // of independence. Subordinates cannot review their supervisor.
                    var cursor=reviewer;
                    while(true)
                    {
                        if(cursor.MemberId==plan.MemberId){reasons.Add("REVIEWER_CONFLICT");break;}
                        if(cursor.ReportsTo is null)break;
                        cursor=members[cursor.ReportsTo];
                    }
                }
            }
            if(revoked)reasons.Add("ASSESSMENT_REVOKED_DECLARED");
            gaps.Add(new(module,floor,Array.AsReadOnly(reasons.ToArray())));
        }
        var ready=assessment.Status=="DECLARED_CERTIFICATION_REVIEW_READY"&&gaps.All(x=>x.Reasons.Count==0);
        var status=ready?"DECLARED_COMPETENCY_REVIEW_READY":assessment.Status=="RETRAINING_REQUIRED"||revoked?
            "RETRAINING_REQUIRED":"COMPETENCY_REVIEW_INCOMPLETE";
        return new(status,assessment.Status,Array.AsReadOnly(gaps.ToArray()),ready?assessment.ValidUntilUtc:null);
    }

    // Reject only exact known aggregate hashes of the current canonical plan.
    // Absence from this finite set does not authenticate a declaration, nor
    // detect wrapped/transformed or other historical plan artifacts.
    public static bool ContainsKnownSimulationArtifact(RacOrganizationTrainingPolicy.Plan plan,
        IReadOnlyList<RacOrganizationTrainingPolicy.Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);
        var hashes=KnownSimulationHashes(RunCatalogs(plan));
        return observations.Any(x=>hashes.Contains(x.EvidenceSha256));
    }

    private static HashSet<string> KnownSimulationHashes(Catalog[] catalogs)
        =>catalogs.SelectMany(x=>new[]{x.InputSha256,x.ResultSha256,x.EvidenceSha256})
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Scope-only catalog description for the owner University read projection.
    // No roster, evidence or reviewed competency claim is needed to describe a floor.
    public sealed record ModuleCatalog(string ModuleId,int MinimumCatalogCases,string CatalogStatus);
    public static IReadOnlyList<ModuleCatalog> DescribeCurriculum(RacOrganizationTrainingPolicy.Plan plan)
        =>DescribeCatalog(plan,RunCatalogs(plan));

    private static IReadOnlyList<ModuleCatalog> DescribeCatalog(RacOrganizationTrainingPolicy.Plan plan,Catalog[] catalogs)
        =>Array.AsReadOnly(plan.RequiredModules.Select(module=>
        {
            var cases=catalogs.SelectMany(c=>c.Modules.Where(m=>m.ModuleId==module).SelectMany(m=>m.Cases)).ToArray();
            var floor=cases.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count();
            return new ModuleCatalog(module,floor,floor==0?"RUBRIC_NOT_COVERED":
                cases.Any(c=>!c.MatchesExpected)?"POLICY_EXERCISE_MISMATCH":"RUBRIC_FLOOR_ONLY");
        }).ToArray());

    private static Catalog[] RunCatalogs(RacOrganizationTrainingPolicy.Plan plan)
    {
        var v1=RacOrganizationTrainingExercise.Run(plan);
        var v2=RacOrganizationTrainingExerciseV2.Run(plan);
        var v3=RacOrganizationTrainingExerciseV3.Run(plan);
        var v4=RacOrganizationTrainingExerciseV4.Run(plan);
        var v5=RacOrganizationTrainingExerciseV5.Run(plan);
        var v6=RacOrganizationTrainingExerciseV6.Run(plan);
        return [
            new(v1.Modules,v1.InputSha256,v1.ResultSha256,v1.EvidenceSha256),
            new(v2.Modules,v2.InputSha256,v2.ResultSha256,v2.EvidenceSha256),
            new(v3.Modules,v3.InputSha256,v3.ResultSha256,v3.EvidenceSha256),
            new(v4.Modules,v4.InputSha256,v4.ResultSha256,v4.EvidenceSha256),
            new(v5.Modules,v5.InputSha256,v5.ResultSha256,v5.EvidenceSha256),
            new(v6.Modules,v6.InputSha256,v6.ResultSha256,v6.EvidenceSha256)];
    }

    private static bool Digest(string? value)=>value is {Length:64}&&value.All(c=>c is >= 'A' and <= 'F' or >= '0' and <= '9');
    private static bool ValidId(string? value)=>value is {Length:>0 and <=80}&&value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
    private static bool ValidRole(string? value)=>value is {Length:>0 and <=80}&&value.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
}
