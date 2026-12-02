using RAC.Infrastructure;
namespace RAC.Application;

// Predefined exploratory hypotheses, never eligible for legacy freeze identity.
public static class GabrielExitExploratoryPlan
{
    public const string Version = "EXIT_EXPLORATORY_V1";
    public static IReadOnlyList<ResearchExperimentPlan.Row> Build(IEnumerable<string>? symbols=null)
        => ResearchExperimentPlan.Build(symbols)
            .Where(x=>x.Parameters.CandleMinutes==60)
            .SelectMany(x=>new[]{(Stop:1m,Target:2m),(Stop:1.5m,Target:3m)}
                .Select(exit=>x with {Parameters=x.Parameters with {StopPct=exit.Stop,TargetPct=exit.Target}}))
            .ToArray();
}
