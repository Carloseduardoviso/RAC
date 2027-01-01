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
if(args.Length>0&&args[0]=="dataset-payload-transition")
    return DatasetPayloadTransitionCommand(args);
if(args.Length>0&&args[0].StartsWith("--archive-",StringComparison.Ordinal))
    return ArchiveCommand(args);

var reviewScenario = args.SequenceEqual(new[]{"--scenario","review"},StringComparer.Ordinal);
if (args.Length != 0 && !reviewScenario)
{
    Console.Error.WriteLine("Use no arguments, --scenario review, --archive-save DIRECTORY EXPORT, --archive-query DIRECTORY HASH CUTOFF, --archive-versions DIRECTORY CUTOFF, --archive-compare DIRECTORY BASE_HASH BASE_CUTOFF REVIEW_HASH REVIEW_CUTOFF, --archive-content-review DIRECTORY HASH CUTOFF CATALOG_TEMPLATE DECLARATIONS_JSON, batch-quality --fixture LOCAL_JSON, or dataset-payload-transition --scenario compatible|breaking|unavailable.");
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