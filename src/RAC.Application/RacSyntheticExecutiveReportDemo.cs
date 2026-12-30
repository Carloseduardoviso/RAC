using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;

namespace RAC.Application;

/// <summary>The fixed fictional report shown by the read-only portal demonstration.</summary>
public static class RacSyntheticExecutiveReportDemo
{
    public static RacSyntheticExecutiveReportPackage.Export Build()
    {
        MetricKey cost = new(Category.Costs, "demo-cost", "BRL");
        MetricKey count = new(Category.Operations, "demo-count", "COUNT");
        Window january = new(new(2028, 1, 1), new(2028, 2, 1));
        Window february = new(new(2028, 2, 1), new(2028, 3, 1));
        var request = new RacSyntheticExecutiveReportSeries.Request(
            "SYNTHETIC_ONLY", "PAPER_DEMO", "demo-executive", Cadence.Monthly,
            new(2028, 3, 20), 2, [cost, count]);
        Observation[] rows =
        [
            new("PAPER_DEMO","demo-executive",january,cost,123.45m,true,new('A',64)),
            new("PAPER_DEMO","demo-executive",january,count,4m,true,new('B',64)),
            new("PAPER_DEMO","demo-executive",february,cost,98.76m,true,new('C',64)),
            new("PAPER_DEMO","demo-executive",february,count,0m,true,new('D',64))
        ];
        return RacSyntheticExecutiveReportPackage.Build(request, rows);
    }
}