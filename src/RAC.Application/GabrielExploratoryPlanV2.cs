using RAC.Infrastructure;
namespace RAC.Application;

// Exploratory only: deliberately excluded from the V1 persistence and freeze plan.
public static class GabrielExploratoryPlanV2
{
    public const string Version = "EXPLORATORY_V2";
    public static IReadOnlyList<ResearchExperimentPlan.Row> Build(IEnumerable<string>? symbols=null)
        => ResearchExperimentPlan.Build(symbols)
            .Where(x=>x.Parameters.CandleMinutes==60)
            .SelectMany(x=>new[]{15,30}.Select(minutes=>x with {Parameters=x.Parameters with {CandleMinutes=minutes}}))
            .ToArray();
}
