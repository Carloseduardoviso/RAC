using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacSyntheticExecutiveReport;
using Window=RAC.Application.RacExecutiveReportPeriods.Window;
using Source=RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>Aggregate documentary reconciliation of independent fictional demands,
/// closed receipt rosters and declared records; no assignment, ranking or decision.</summary>
public static class RacSyntheticDepartmentDeliveryReportSource
{
    public sealed record Demand(string DepartmentId,string DemandId,DateOnly DeclaredOn,int PlannedDeliveries);
    public sealed record Coverage(string DepartmentId,string DemandId,IReadOnlyList<string> ExpectedDeliveryIds);
    public sealed record Receipt(string DepartmentId,string DemandId,string DeliveryId,DateOnly RecordedOn);

    public static IReadOnlyList<MetricKey> Metrics { get; }=Array.AsReadOnly(new MetricKey[]
    {
        new(Category.Goals,"demo-demand-departments","COUNT"),
        new(Category.Goals,"demo-demand-declared-deliveries","COUNT"),
        new(Category.Goals,"demo-demand-covered-departments","COUNT"),
        new(Category.Goals,"demo-demand-unknown-departments","COUNT"),
        new(Category.Goals,"demo-demand-linked-deliveries","COUNT")
    });

    public static IReadOnlyList<Source> Build(string environment,string portfolio,Window window,
        IReadOnlyList<Demand> demands,IReadOnlyList<Coverage> coverage,IReadOnlyList<Receipt> receipts)
    {
        ArgumentNullException.ThrowIfNull(window);
        var span=window.EndExclusive.DayNumber-window.StartInclusive.DayNumber;
        if(environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||!Demo(portfolio,"demo-")||
            window.StartInclusive==default||span is <1 or >366)
            throw new ArgumentException("Invalid fictional demand reporting window.");
        var declared=Freeze(demands,1,100);
        var covered=Freeze(coverage,0,100);
        var observed=Freeze(receipts,0,1000);
        if(declared.Any(x=>x is null||!Demo(x.DepartmentId,"demo-department-")||!Demo(x.DemandId,"demo-demand-")||
                x.DeclaredOn==default||x.DeclaredOn>window.StartInclusive||x.PlannedDeliveries is <0 or >1_000_000)||
            declared.Select(x=>x.DepartmentId).Distinct(StringComparer.Ordinal).Count()!=declared.Length||
            declared.Select(x=>x.DemandId).Distinct(StringComparer.Ordinal).Count()!=declared.Length)
            throw new ArgumentException("Invalid or duplicated fictional demand declaration.");
        var pairs=declared.ToDictionary(x=>x.DepartmentId,x=>x.DemandId,StringComparer.Ordinal);
        bool Matches(string? department,string? demand)=>department is not null&&demand is not null&&
            pairs.TryGetValue(department,out var expected)&&expected==demand;
        if(covered.Any(x=>x is null||!Matches(x.DepartmentId,x.DemandId))||
            covered.Select(x=>x.DepartmentId).Distinct(StringComparer.Ordinal).Count()!=covered.Length||
            observed.Any(x=>x is null||!Matches(x.DepartmentId,x.DemandId)||!Demo(x.DeliveryId,"demo-delivery-")||
                x.RecordedOn<window.StartInclusive||x.RecordedOn>=window.EndExclusive)||
            observed.Select(x=>x.DeliveryId).Distinct(StringComparer.Ordinal).Count()!=observed.Length)
            throw new ArgumentException("Invalid, duplicate or foreign fictional receipt linkage.");
        var remaining=1000;
        var expectedIds=new HashSet<string>(StringComparer.Ordinal);
        var canonicalCoverage=new List<Coverage>();
        foreach(var declaration in covered)
        {
            var ids=Freeze(declaration.ExpectedDeliveryIds,0,remaining);
            remaining-=ids.Length;
            if(ids.Any(id=>!Demo(id,"demo-delivery-")||!expectedIds.Add(id)))
                throw new ArgumentException("Invalid or duplicated fictional receipt roster.");
            canonicalCoverage.Add(declaration with{ExpectedDeliveryIds=Array.AsReadOnly(ids.Order(StringComparer.Ordinal).ToArray())});
        }
        var actual=observed.ToLookup(x=>x.DepartmentId,StringComparer.Ordinal);
        var complete=canonicalCoverage.Count(x=>x.ExpectedDeliveryIds.ToHashSet(StringComparer.Ordinal)
            .SetEquals(actual[x.DepartmentId].Select(r=>r.DeliveryId)));
        decimal?[] values=[declared.Length,declared.Sum(x=>(long)x.PlannedDeliveries),complete,
            declared.Length-complete,complete==declared.Length?observed.LongLength:null];
        var evidence=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_DEPARTMENT_DELIVERY_V1",Environment=environment,Portfolio=portfolio,Window=window,
            Demands=declared.OrderBy(x=>x.DepartmentId,StringComparer.Ordinal).ToArray(),
            Coverage=canonicalCoverage.OrderBy(x=>x.DepartmentId,StringComparer.Ordinal).ToArray(),
            Receipts=observed.OrderBy(x=>x.DeliveryId,StringComparer.Ordinal).ToArray()
        })));
        return Array.AsReadOnly(Metrics.Select((metric,index)=>new Source(environment,portfolio,window,metric,values[index],
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_SYNTHETIC_DEPARTMENT_DELIVERY_REPORT_SOURCE_V1",Environment=environment,Portfolio=portfolio,
                Window=window,Metric=metric,Review=evidence
            }))))).ToArray());
    }

    private static T[] Freeze<T>(IReadOnlyList<T> source,int least,int most)
    {
        if(source is null||source.Count<least||source.Count>most)
            throw new ArgumentException("Invalid fictional declaration population.");
        var rows=source.Take(most+1).ToArray();
        if(rows.Length!=source.Count||rows.Length<least||rows.Length>most)
            throw new ArgumentException("Fictional declaration population changed.");
        return rows;
    }

    private static bool Demo(string? value,string prefix)=>value is {Length:<=80}&&value.Length>prefix.Length&&
        value.StartsWith(prefix,StringComparison.Ordinal)&&value.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
}