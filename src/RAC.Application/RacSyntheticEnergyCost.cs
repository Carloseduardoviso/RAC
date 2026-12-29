using static RAC.Application.RacCorporateCostAttribution;

namespace RAC.Application;

/// <summary>Fictional energy estimates from declared watts, hours and tariffs.
/// Reuses exact-cent read-only attribution without measuring or controlling devices.</summary>
public static class RacSyntheticEnergyCost
{
    public sealed record Observation(string Id,string SourceKey,decimal? Wattage,decimal? Hours,
        decimal? TariffBrlPerKwh,IReadOnlyList<Share> Shares);
    public sealed record Report(decimal TotalKwh,RacCorporateCostAttribution.Report Attribution)
    {
        public bool MeasuredEnergyVerified => false;
        public bool RealCostVerified => false;
        public bool ExecutionAuthorized => false;
        public bool BudgetChangeAuthorized => false;
    }

    public static Report Estimate(string mode,Period period,DateOnly asOf,IReadOnlyList<Recipient> roster,
        IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(observations);
        int days=period.End.DayNumber-period.Start.DayNumber+1;
        if(mode!="SYNTHETIC_ONLY"||days is <1 or >366||period.End>asOf||
            observations.Count is <1 or >1000)
            throw new ArgumentException("Invalid synthetic energy scope.");
        var costs=new List<CostEvidence>(observations.Count);
        decimal totalKwh=0m;
        foreach(var row in observations)
        {
            if(row is null||row.Wattage is not decimal watts||row.Hours is not decimal hours||
                row.TariffBrlPerKwh is not decimal tariff||watts is <0m or >100000m||
                hours<0m||hours>days*24m||tariff is <0m or >100m)
                throw new ArgumentException("Missing or out-of-range declared energy inputs.");
            decimal kwh=watts*hours/1000m;
            long cents=(long)Math.Round(kwh*tariff*100m,0,MidpointRounding.AwayFromZero);
            totalKwh+=kwh;
            costs.Add(new(row.Id,row.SourceKey,period,"BRL",CostCategory.Energy,cents,true,row.Shares));
        }
        return new(totalKwh,RacCorporateCostAttribution.Evaluate(period,asOf,roster,costs,[]));
    }
}
