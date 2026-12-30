using System.Text.Json;
using RAC.Application;
using static RAC.Application.RacSyntheticUniversityCohortReview;

// Fixed fictional cohort. No external input, runtime, persistence or authority.
if (args.Length != 0)
{
    Console.Error.WriteLine("This demonstration has no arguments. It emits a fixed fictional report to stdout.");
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
var report=Evaluate(asOf,
    [Sample("demo-a","MARKET_DISCOVERY",1),Sample("demo-b","CAPITAL_ANALYSIS",90,false),
     Sample("demo-c","UNDECLARED_ROLE")]);
var payload=new { SchemaVersion=1,AsOf=asOf,Report=report };
Console.WriteLine(JsonSerializer.Serialize(payload,new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true}));
return 0;