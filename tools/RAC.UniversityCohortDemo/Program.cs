using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacSyntheticUniversityCohortReview;
using Archive=RAC.Application.RacSyntheticUniversityCohortArchive;

// Fixed fictional reports and an explicitly selected local aggregate archive.
// No operational data source, runtime or authority.
if(args.Length>0&&args[0]=="batch-quality")
    return BatchQualityCommand(args);
if(args.Length>0&&args[0]=="component-contract-review")
    return ComponentContractReviewCommand(args);
if(args.Length>0&&args[0]=="dataset-payload-transition")
    return DatasetPayloadTransitionCommand(args);
if(args.Length>0&&args[0]=="competency-review")
    return DeclaredCompetencyReviewCommand(args);
if(args.Length>0&&args[0]=="competency-history-review")
    return DeclaredCompetencyReviewCommand(args,withHistory:true);
if(args.Length>0&&args[0]=="competency-tool-review")
    return DeclaredCompetencyReviewCommand(args,withTools:true);
if(args.Length>0&&args[0].StartsWith("--archive-",StringComparison.Ordinal))
    return ArchiveCommand(args);

var reviewScenario = args.SequenceEqual(new[]{"--scenario","review"},StringComparer.Ordinal);
if (args.Length != 0 && !reviewScenario)
{
    Console.Error.WriteLine("Use no arguments, --scenario review, --archive-save DIRECTORY EXPORT, --archive-query DIRECTORY HASH CUTOFF, --archive-versions DIRECTORY CUTOFF, --archive-compare DIRECTORY BASE_HASH BASE_CUTOFF REVIEW_HASH REVIEW_CUTOFF, --archive-content-review DIRECTORY HASH CUTOFF CATALOG_TEMPLATE DECLARATIONS_JSON, batch-quality --fixture LOCAL_JSON, dataset-payload-transition --scenario compatible|breaking|unavailable, competency-review --scenario complete|incomplete|mismatch, competency-history-review --scenario recent|review-required|mismatch, competency-tool-review --scenario complete|tool-missing|tool-revoked|practice-incomplete, or component-contract-review --scenario mixed.");
    return 2;
}
var asOf = new DateTimeOffset(2026,12,30,12,0,0,TimeSpan.Zero);
Member Sample(string id,string role,int? recentDays=null,bool declaredPassed=true)
{
    var plan=RacOrganizationTrainingPolicy.Create(id,role);
    var observations=recentDays.HasValue && plan.RequiredModules.Count>0
        ? new[]{new RacOrganizationTrainingPolicy.Observation(plan.RequiredModules[0],new string('A',64),
              declaredPassed,asOf.AddDays(-recentDays.Value),plan.PlanId)}
        : Array.Empty<RacOrganizationTrainingPolicy.Observation>();
    return new(id,role,observations);
}
Archive.ExportJson(Console.OpenStandardOutput(),asOf,
    [Sample("demo-a","MARKET_DISCOVERY",1),Sample("demo-b","CAPITAL_ANALYSIS",reviewScenario?1:90,reviewScenario),
     Sample("demo-c","UNDECLARED_ROLE")]);
return 0;

static int ComponentContractReviewCommand(string[] args)
{
    // Fixed fictional declarations only. No system discovery, data source,
    // external input, runtime compatibility or deployment inference.
    if(args.Length!=3||args[1]!="--scenario"||args[2]!="mixed")
    {
        Console.Error.WriteLine("Select exactly one fixed fictional component contract review scenario.");
        return 2;
    }
    var label=new RacSyntheticDataContractComparison.Field("demo-label",
        RacSyntheticDataContractComparison.FieldType.Text,true,false,80);
    var optional=new RacSyntheticDataContractComparison.Field("demo-optional",
        RacSyntheticDataContractComparison.FieldType.Integer,false,true,null);
    var registry=RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",[
        new("demo-record",1,[label]),new("demo-record",2,[label,optional]),
        new("demo-record",3,[label,optional with{Required=true}])]);
    using var snapshot=new MemoryStream();
    RacSyntheticDataContractSnapshot.Write(snapshot,registry);
    var snapshotDigest=Convert.ToHexString(SHA256.HashData(snapshot.ToArray()));
    snapshot.Position=0;
    var restored=RacSyntheticDataContractSnapshot.Read(snapshot);
    string[] nodes=["demo-a","demo-b","demo-c","demo-d","demo-e"];
    var ab=new RacSyntheticComponentGraph.Edge("demo-a","demo-b");
    var ba=new RacSyntheticComponentGraph.Edge("demo-b","demo-a");
    var bc=new RacSyntheticComponentGraph.Edge("demo-b","demo-c");
    var cd=new RacSyntheticComponentGraph.Edge("demo-c","demo-d");
    var de=new RacSyntheticComponentGraph.Edge("demo-d","demo-e");
    var report=RacSyntheticComponentContractReview.Build("SYNTHETIC_ONLY",nodes,[ab,ab,ba,bc,cd,de],restored,[
        new(ab,"demo-record",1,2),new(bc,"demo-record",1,3),new(cd,"demo-record",1,9),new(de,"demo-record",2,2)]);
    JsonSerializer.Serialize(Console.OpenStandardOutput(),new
    {
        Schema="RAC_SYNTHETIC_COMPONENT_CONTRACT_DEMO_V1",Scope="SYNTHETIC_ONLY",
        Scenario=args[2],RegistrySnapshotSha256=snapshotDigest,Report=report
    });
    return 0;
}

static int DatasetPayloadTransitionCommand(string[] args)
{
    // Only these fixed scenarios exist; no file path or caller-supplied payload
    // is accepted. Exit zero means the review ran, not that deployment is ready.
    if(args.Length!=3||args[1]!="--scenario"||args[2] is not ("compatible" or "breaking" or "unavailable"))
    {
        Console.Error.WriteLine("Select exactly one fixed fictional payload transition scenario.");
        return 2;
    }
    var target=args[2] switch{"compatible"=>2,"breaking"=>3,_=>4};
    var label=new RacSyntheticDataContractComparison.Field("demo-label",
        RacSyntheticDataContractComparison.FieldType.Text,true,false,80);
    var count=new RacSyntheticDataContractComparison.Field("demo-count",
        RacSyntheticDataContractComparison.FieldType.Integer,false,true,null);
    var registry=RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",[
        new("demo-record",1,[label]),new("demo-record",2,[label,count]),
        new("demo-record",3,[label,count with{Required=true}])]);
    var temporal=new RacPointInTimeSnapshot.DataContract("demo-dataset","demo-schema","demo-source",
        ["demo-a","demo-b"]);
    var binding=new RacSyntheticDatasetLineageQuery.Binding("DEMO-CARD","DEMO-SOURCE","demo-dataset","demo-source",
        "demo-schema","demo-record",1,["demo-a","demo-b"]);
    var inputs=new RacSyntheticDatasetPayloadTransition.Payload[]{
        new("demo-a",Encoding.UTF8.GetBytes("""{"demo-label":"fixture-value-a"}""")),
        new("demo-b",Encoding.UTF8.GetBytes("""{"demo-label":"fixture-value-b"}"""))};
    var at=new DateTimeOffset(2026,1,1,12,0,0,TimeSpan.Zero);
    var contractHash=RacPointInTimeSnapshot.CreateContractHash(temporal);
    var revisions=inputs.Select(x=>new RacPointInTimeSnapshot.Revision(contractHash,x.Key,1,
        at,at.AddMinutes(1),at.AddMinutes(2),Convert.ToHexString(SHA256.HashData(x.Bytes)),null)).ToArray();
    var archive=RacSyntheticPointInTimeArchive.Create(temporal,revisions,at.AddMinutes(10));

    var result=RacSyntheticDatasetPayloadTransition.Inspect(
        [new("DEMO-CARD",2,"DEMO-LICENSE","DEMO-SOURCE",null)],registry,binding,archive,target,inputs);
    // Project only declared identity and validation findings, not payload text.
    var report=new
    {
        Schema="RAC_SYNTHETIC_DATASET_PAYLOAD_TRANSITION_DEMO_V1",Scope="SYNTHETIC_ONLY",
        Scenario=args[2],result.Transition.Status,SourceVersion=result.Transition.Lineage.SelectedContract.Version,
        result.Transition.RequestedTargetVersion,TargetVersion=result.Transition.TargetContract?.Version,
        result.Transition.BreakingTransitions,
        Rows=result.Rows.Select(x=>new{x.Key,x.SelectedRevisionVersion,x.PayloadSha256,
            SourceValid=x.Source.Valid,SourceFindings=x.Source.Findings,
            TargetValid=x.Target?.Valid,TargetFindings=x.Target?.Findings}),
        result.SourceAuthenticityVerified,result.HistoricalCompletenessVerified,result.RuntimeCompatibilityVerified,
        result.DeploymentAuthorized,result.SchemaActivated,result.ExecutionAuthorized,result.TradingAuthorized,
        result.TrainingAuthorized
    };
    JsonSerializer.Serialize(Console.OpenStandardOutput(),report);
    return 0;
}


static int DeclaredCompetencyReviewCommand(string[] args,bool withHistory=false,bool withTools=false)
{
    // Fixed fictional declarations only. No caller-supplied member,
    // evidence, file, clock or roster, and no operational permission grant.
    if(args.Length!=3||args[1]!="--scenario"||
        (withHistory?args[2] is not ("recent" or "review-required" or "mismatch"):
            withTools?args[2] is not ("complete" or "tool-missing" or "tool-revoked" or "practice-incomplete"):
            args[2] is not ("complete" or "incomplete" or "mismatch")))
    {
        Console.Error.WriteLine(withHistory?"Select exactly one fixed fictional competency history scenario.":
            withTools?"Select exactly one fixed fictional competency tool review scenario.":
            "Select exactly one fixed fictional competency review scenario.");
        return 2;
    }
    var member=withTools?"synthetic-specialist-review":"demo-member";
    const string reviewer="demo-reviewer";
    const string reviewerRole="AUDIT";
    var now=new DateTimeOffset(2027,1,1,12,0,0,TimeSpan.Zero);
    static string Digest(string s)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    var plan=RacOrganizationTrainingPolicy.Create(member,"MARKET_DISCOVERY");
    var policy=Digest("fictional-policy");
    // The pure hierarchy validator requires canonical virtual founding roles;
    // this roster is constructed in memory, never read from an active registry.
    var roster=RacOrganization.Leaders.Select(x=>new RacCompetencyTrainingReview.RegistryMember(
        x.Id,x.Role,x.ReportsTo,"REGISTERED"))
        .Append(new(member,plan.Role,"rebeca","REGISTERED"))
        .Append(new(reviewer,reviewerRole,"carlos","ACTIVE")).ToArray();
    var criteria=plan.RequiredModules.Select(m=>new RacCompetencyCertification.Criterion(
        m,Digest("criterion-"+m),now.AddDays(-3),16)).ToArray();
    var details=criteria.Select(c=>new RacCompetencyCertification.PracticalEvidence(
        c.ModuleId,plan.PlanId,policy,Digest("fixture-"+c.ModuleId),c.CriterionSha256,
        now.AddDays(-2),"TRAINING_ISOLATED",16,16)).ToArray();
    var reviews=details.Select(p=>new RacCompetencyCertification.Review(
        p.ModuleId,plan.PlanId,policy,reviewer,p.EvidenceSha256,p.CriterionSha256,
        Digest("review-"+p.ModuleId),now.AddDays(-1),true)).ToArray();
    var nominations=criteria.Select(c=>new RacCompetencyTrainingReview.Nomination(
        c.ModuleId,plan.PlanId,policy,c.CriterionSha256,reviewer,reviewerRole,
        now.AddDays(-3),Digest("nomination-"+c.ModuleId))).ToArray();
    var declarations=details.Select(p=>new RacOrganizationTrainingPolicy.Observation(
        p.ModuleId,p.EvidenceSha256,true,p.ObservedUtc,p.PlanId)).ToArray();
    if(withHistory)
    {
        // Keep the same current fixture. Only the separately supplied fixed
        // history changes, so an older negative is not erased by the new pass.
        var prior=args[2] switch
        {
            "recent"=>declarations[0] with{ObservedUtc=now.AddDays(-100),EvidenceSha256=Digest("historical-pass")},
            "review-required"=>declarations[0] with{ObservedUtc=now.AddDays(-4),EvidenceSha256=Digest("historical-negative"),Passed=false},
            _=>declarations[0] with{ObservedUtc=now.AddDays(-1),EvidenceSha256=Digest("historical-mismatch")}
        };
        RacDeclaredCompetencyReview.HistoryReport historical;
        try
        {
            historical=RacDeclaredCompetencyReview.EvaluateWithHistory(plan,policy,roster,declarations,
                declarations.Append(prior).ToArray(),criteria,details,reviews,nominations,TimeSpan.FromDays(30),now);
        }
        catch(ArgumentException)
        {
            Console.Error.WriteLine("Inconsistent fictional competency history.");
            return 2;
        }
        JsonSerializer.Serialize(Console.OpenStandardOutput(),new
        {
            Schema="RAC_DECLARED_COMPETENCY_HISTORY_REVIEW_DEMO_V1",Scope="SYNTHETIC_ONLY",Scenario=args[2],
            historical.Status,historical.CurrentReviewStatus,HistoricalReviewStatus=historical.HistoricalReview.Status,
            CurrentModules=historical.CurrentModules.Select(x=>new{x.ModuleId,x.MinimumCatalogCases,x.Reasons}),
            HistoricalModules=historical.HistoricalReview.Modules.Select(x=>new{x.ModuleId,x.RecentPassedCount,
                x.RecentFailedCount,x.StalePassedCount,x.StaleFailedCount,x.ReusedDigestObservationCount,x.Status}),
            historical.HistoricalReview.KnownSyntheticArtifactDeclared,historical.HistoryVerified,
            historical.PracticeVerified,historical.IndependentReviewVerified,historical.CertificationAuthorized,
            historical.CareerAuthorized,historical.ActivationAuthorized,historical.TradingAuthorized
        });
        return 0;
    }
    if(args[2] is "incomplete" or "practice-incomplete")
        details=details[..^1];
    else if(args[2]=="mismatch")
        details[0]=details[0] with{EvidenceSha256=Digest("unrelated-fictional-document")};

    RacCompetencyTrainingReview.Report result;
    try
    {
        result=RacDeclaredCompetencyReview.Evaluate(plan,policy,roster,declarations,criteria,
            details,reviews,nominations,TimeSpan.FromDays(30),now);
    }
    catch(ArgumentException)
    {
        Console.Error.WriteLine("Inconsistent fictional competency declaration.");
        return 2;
    }
    if(withTools)
    {
        // Separate fixed tool declarations share only the subject, canonical
        // curriculum and cutoff. Never infer a tool receipt from a practice pass,
        // or practical evidence from a tool inventory finding.
        var requirements=plan.RequiredModules.Select((module,index)=>
            new RacSyntheticCompetencyToolInventory.Requirement(module,$"synthetic-tool-{index}","v1",
                Digest("tool-artifact-"+module))).ToArray();
        var receipts=requirements.Select(x=>new RacSyntheticCompetencyToolInventory.Evidence(
            plan.MemberId,plan.Role,plan.PlanId,x.ModuleId,x.ToolId,x.Version,x.ArtifactSha256,
            "TRAINING_ISOLATED",Digest("tool-source-"+x.ModuleId),
            now.AddDays(-2),now.AddDays(-1),now.AddDays(5),false)).ToArray();
        if(args[2]=="tool-missing")receipts=receipts[1..];
        else if(args[2]=="tool-revoked")receipts[0]=receipts[0] with{Revoked=true};
        var inventory=RacSyntheticCompetencyToolInventory.Build(
            new(plan.MemberId,plan.Role,plan.PlanId,now,true),requirements,receipts);
        // No composite readiness or authority. Keep independent assessment results.
        JsonSerializer.Serialize(Console.OpenStandardOutput(),new
        {
            Schema="RAC_DECLARED_COMPETENCY_TOOL_REVIEW_DEMO_V1",Scope="SYNTHETIC_ONLY",Scenario=args[2],
            CompetencyReviewStatus=result.Status,ToolInventoryStatus=inventory.Status,
            CompetencyModules=result.Modules.Select(x=>new{x.ModuleId,x.MinimumCatalogCases,x.Reasons}),
            ToolModules=inventory.Modules.Select(x=>new{x.ModuleId,x.RequiredToolCount,x.CoveredToolCount,x.Findings}),
            inventory.ExpectedModuleCount,inventory.FullyCoveredModuleCount,
            inventory.ExpectedToolBindingCount,inventory.CoveredToolBindingCount,
            result.PracticeVerified,result.IndependentReviewVerified,result.CertificationAuthorized,
            result.CareerAuthorized,result.ActivationAuthorized,result.TradingAuthorized,
            inventory.IndependentEvidenceAuthenticated,inventory.ToolHomologationVerified,
            inventory.ToolUseAuthorized,inventory.RoleChangeAuthorized,inventory.HiringAuthorized
        });
        return 0;
    }
    // Show a documentary assessment only, not identity, evidence bytes or digests.
    var report=new
    {
        Schema="RAC_DECLARED_COMPETENCY_REVIEW_DEMO_V1",Scope="SYNTHETIC_ONLY",
        Scenario=args[2],result.Status,
        Modules=result.Modules.Select(x=>new{x.ModuleId,x.MinimumCatalogCases,x.Reasons}),
        result.PracticeVerified,result.IndependentReviewVerified,result.CertificationAuthorized,
        result.CareerAuthorized,result.ActivationAuthorized,result.TradingAuthorized
    };
    JsonSerializer.Serialize(Console.OpenStandardOutput(),report);
    return 0;
}
static int BatchQualityCommand(string[] args)
{
    if(args.Length!=3||args[1]!="--fixture"||string.IsNullOrWhiteSpace(args[2]))
    {
        Console.Error.WriteLine("Select exactly one local fictional JSON fixture.");
        return 2;
    }
    try
    {
        // Reject remote/redirected paths before opening any file. Only the explicitly selected fixture is read.
        var path=Path.GetFullPath(args[2]);
        var root=Path.GetPathRoot(path);
        if(root is null||args[2].StartsWith("//",StringComparison.Ordinal)||
            args[2].StartsWith(@"\\",StringComparison.Ordinal)||root.StartsWith(@"\\",StringComparison.Ordinal)||
            new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Ram))
            throw new InvalidDataException("Local fixture required.");
        for(var directory=Path.GetDirectoryName(path);!string.IsNullOrEmpty(directory);directory=Path.GetDirectoryName(directory))
            if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Local fixture required.");
        if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
            throw new InvalidDataException("Local fixture required.");

        using var input=File.OpenRead(path);
        return RacSyntheticBatchQualityProjection.ExportJson(input,Console.OpenStandardOutput())?0:2;
    }
    catch(Exception ex) when(ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
    {
        Console.Error.WriteLine("Invalid or unavailable fictional batch fixture.");
        return 2;
    }
}

static int ArchiveCommand(string[] args)
{
    try
    {
        if(args.Length==3&&args[0]=="--archive-save")
        {
            using var input=File.OpenRead(args[2]);
            Console.WriteLine(new RacSyntheticUniversityCohortArchiveStore(args[1]).Save(input));
            return 0;
        }
        if(args.Length==4&&args[0]=="--archive-query"&&TryCutoff(args[3],out var cutoff))
        {
            var snapshot=new RacSyntheticUniversityCohortArchiveStore(args[1]).Query(args[2],cutoff);
            Archive.Write(Console.OpenStandardOutput(),snapshot);
            return 0;
        }
        if(args.Length==6&&args[0]=="--archive-compare"&&TryCutoff(args[3],out cutoff)&&TryCutoff(args[5],out var reviewCutoff))
        {
            RacSyntheticUniversityCohortHistoryComparison.ExportJson(Console.OpenStandardOutput(),
                new RacSyntheticUniversityCohortArchiveStore(args[1]),args[2],cutoff,args[4],reviewCutoff);
            return 0;
        }
        if(args.Length==6&&args[0]=="--archive-content-review"&&TryCutoff(args[3],out cutoff))
        {
            using var input=File.OpenRead(args[5]);
            var declarations=RacSyntheticUniversityContentPlanReview.ReadDeclarations(input);
            RacSyntheticUniversityContentPlanReview.ExportJson(Console.OpenStandardOutput(),
                new RacSyntheticUniversityCohortArchiveStore(args[1]),args[2],cutoff,args[4],declarations);
            return 0;
        }
        if(args.Length==3&&args[0]=="--archive-versions"&&TryCutoff(args[2],out cutoff))
        {
            var versions=new RacSyntheticUniversityCohortArchiveStore(args[1]).QueryAtCutoff(cutoff);
            Console.WriteLine(JsonSerializer.Serialize(new {AsOf=cutoff.ToUniversalTime(),versions.Status,versions.Conflict,
                Identities=versions.Versions.Select(x=>x.ArchiveSha256)},new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            return 0;
        }
    }
    catch(Exception ex) when(ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException)
    {
        Console.Error.WriteLine("Invalid or unavailable fictional export/archive.");
        return 2;
    }
    Console.Error.WriteLine("Select an archive directory, export or exact identity, and an explicit ISO-8601 cutoff.");
    return 2;
}

static bool TryCutoff(string value,out DateTimeOffset cutoff)=>DateTimeOffset.TryParseExact(value,
    new[]{"O","yyyy-MM-dd'T'HH:mm:sszzz"},CultureInfo.InvariantCulture,DateTimeStyles.None,out cutoff)&&cutoff!=default;