using System.Globalization;
using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacSyntheticUniversityCohortReview;
using Archive=RAC.Application.RacSyntheticUniversityCohortArchive;

// Fixed fictional reports and an explicitly selected local aggregate archive.
// No operational data source, runtime or authority.
if(args.Length>0&&args[0].StartsWith("--archive-",StringComparison.Ordinal))
    return ArchiveCommand(args);

var reviewScenario = args.SequenceEqual(new[]{"--scenario","review"},StringComparer.Ordinal);
if (args.Length != 0 && !reviewScenario)
{
    Console.Error.WriteLine("Use no arguments, --scenario review, --archive-save DIRECTORY EXPORT, --archive-query DIRECTORY HASH CUTOFF, or --archive-versions DIRECTORY CUTOFF.");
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