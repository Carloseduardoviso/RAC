using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>
/// Descriptive report of manually provided, generic fictional observations.
/// No model invocation, selection, fallback, strategy, forecasting, or resource control.
/// </summary>
public static class RacSyntheticModelObservationSummary
{
    public sealed record Model(string Id,int Version);
    public sealed record Observation(Model Model,string CaseId,string Status,decimal? Value,
        long? DeclaredMilliseconds,long? DeclaredRamMiB);
    public sealed record ModelRow(Model Model,int Completed,int Failed,int Missing,
        decimal? MeanDeclaredMilliseconds,long? PeakDeclaredRamMiB);
    public sealed record CaseRow(string CaseId,int ExpectedValues,int KnownValues,decimal? Mean,decimal? Spread);
    public sealed record Report(IReadOnlyList<ModelRow> ModelRows,IReadOnlyList<CaseRow> CaseRows,string EvidenceSha256)
    {
        public bool SelectionAuthorized=>false;
        public bool ModelExecuted=>false;
        public bool PredictionProvided=>false;
        public bool OptimizationPerformed=>false;
        public bool ResourceMeasurementsVerified=>false;
        public bool TradingAuthorized=>false;
    }
    public static Report Summarize(string mode,IReadOnlyList<Model> models,IReadOnlyList<string> cases,
        IReadOnlyList<Observation> observations)
    {
        if(mode!="SYNTHETIC_ONLY"||models is null||cases is null||observations is null||
           models.Count is <2 or >20||cases.Count is <1 or >100||observations.Count>2000)
            throw new ArgumentException("Bounded fictional measurements required.");
        var roster=models.ToArray();var scope=cases.ToArray();var rows=observations.ToArray();
        if(roster.Any(x=>x is null||!Demo(x.Id)||x.Version is <1 or >1000000)||
           roster.Distinct().Count()!=roster.Length||scope.Any(x=>!Demo(x))||
           scope.Distinct(StringComparer.Ordinal).Count()!=scope.Length||
           rows.Any(x=>x is null||!roster.Contains(x.Model)||!scope.Contains(x.CaseId)||
              x.Status is not ("COMPLETED_DECLARED" or "FAILURE_DECLARED")||
              (x.Status=="COMPLETED_DECLARED")!=x.Value.HasValue||
              x.Value is <-1000000m or >1000000m||x.DeclaredMilliseconds is <0 or >86400000||
              x.DeclaredRamMiB is <0 or >10000000)||
           rows.Select(x=>(x.Model,x.CaseId)).Distinct().Count()!=rows.Length)
            throw new ArgumentException("Invalid or duplicate observation declaration.");
        roster=roster.OrderBy(x=>x.Id,StringComparer.Ordinal).ThenBy(x=>x.Version).ToArray();
        scope=scope.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        rows=rows.OrderBy(x=>x.Model.Id,StringComparer.Ordinal).ThenBy(x=>x.Model.Version)
            .ThenBy(x=>x.CaseId,StringComparer.Ordinal).ToArray();
        var modelRows=roster.Select(m=>
        {
            var known=rows.Where(x=>x.Model==m).ToArray();
            bool complete=known.Length==scope.Length;
            return new ModelRow(m,known.Count(x=>x.Status=="COMPLETED_DECLARED"),
                known.Count(x=>x.Status=="FAILURE_DECLARED"),scope.Length-known.Length,
                complete&&known.All(x=>x.DeclaredMilliseconds.HasValue)?known.Average(x=>(decimal)x.DeclaredMilliseconds!.Value):null,
                complete&&known.All(x=>x.DeclaredRamMiB.HasValue)?known.Max(x=>x.DeclaredRamMiB!.Value):null);
        }).ToArray();
        var caseRows=scope.Select(c=>
        {
            var values=rows.Where(x=>x.CaseId==c&&x.Value.HasValue).Select(x=>x.Value!.Value).ToArray();
            bool complete=values.Length==roster.Length;
            return new CaseRow(c,roster.Length,values.Length,complete?values.Average():null,
                complete?values.Max()-values.Min():null);
        }).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_MODEL_OBSERVATION_V1",Models=roster,Cases=scope,Observations=rows})));
        return new(Array.AsReadOnly(modelRows),Array.AsReadOnly(caseRows),digest);
    }
    private static bool Demo(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
