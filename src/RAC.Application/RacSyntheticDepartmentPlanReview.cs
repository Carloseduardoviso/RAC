using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Read-only comparison of declared fictional department plans and completed-period observations.
/// Missing observations are unknown, not zero. No budget decisions or organizational actions.</summary>
public static class RacSyntheticDepartmentPlanReview
{
    public sealed record Declaration(string DepartmentId,long PlannedCostCents,long? DeclaredCostCents,
        long PlannedDeliveries,long? DeclaredDeliveries)
    {
        public long? CostVarianceCents=>DeclaredCostCents-PlannedCostCents;
        public long? DeliveryVariance=>DeclaredDeliveries-PlannedDeliveries;
    }
    public sealed record Summary(long PlannedCostCents,long? DeclaredCostCents,long PlannedDeliveries,long? DeclaredDeliveries)
    {
        public long? CostVarianceCents=>DeclaredCostCents-PlannedCostCents;
        public long? DeliveryVariance=>DeclaredDeliveries-PlannedDeliveries;
    }
    public sealed record Report(IReadOnlyList<Declaration> Rows,Summary Total,int CostObservations,
        int DeliveryObservations,string EvidenceSha256)
    {
        public bool BudgetChangeAuthorized=>false;
        public bool ObservationsIndependentlyVerified=>false;
    }
    public static Report Compare(string mode,DateOnly start,DateOnly end,DateOnly asOf,
        IReadOnlyList<Declaration> declarations)
    {
        if(mode!="SYNTHETIC_ONLY"||start>end||end>asOf||end.DayNumber-start.DayNumber>365||
            declarations is null||declarations.Count is <1 or >1000)
            throw new ArgumentException("Bounded, closed fictional period required.");
        var rows=declarations.ToArray();
        if(rows.Any(r=>r is null||!DemoId(r.DepartmentId)||
            r.PlannedCostCents is <0 or >1000000000000L||r.DeclaredCostCents is <0 or >1000000000000L||
            r.PlannedDeliveries is <0 or >1000000||r.DeclaredDeliveries is <0 or >1000000)||
            rows.Select(r=>r.DepartmentId).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new ArgumentException("Invalid fictional department declaration.");
        rows=rows.OrderBy(r=>r.DepartmentId,StringComparer.Ordinal).ToArray();
        int costs=rows.Count(r=>r.DeclaredCostCents.HasValue),deliveries=rows.Count(r=>r.DeclaredDeliveries.HasValue);
        var total=new Summary(rows.Sum(r=>r.PlannedCostCents),
            costs==rows.Length?rows.Sum(r=>r.DeclaredCostCents!.Value):null,
            rows.Sum(r=>r.PlannedDeliveries),
            deliveries==rows.Length?rows.Sum(r=>r.DeclaredDeliveries!.Value):null);
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_DEPARTMENT_PLAN_V1",Start=start,End=end,AsOf=asOf,Rows=rows})));
        return new(Array.AsReadOnly(rows),total,costs,deliveries,digest);
    }
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}
