using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Source = RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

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
        Source[] primary =
        [
            new("PAPER_DEMO","demo-executive",january,cost,123.45m,new('A',64)),
            new("PAPER_DEMO","demo-executive",january,count,4m,new('B',64)),
            new("PAPER_DEMO","demo-executive",february,cost,98.76m,new('C',64)),
            new("PAPER_DEMO","demo-executive",february,count,0m,new('D',64))
        ];
        Source[] review =
        [
            new("PAPER_DEMO","demo-executive",january,cost,123.45m,new('E',64)),
            new("PAPER_DEMO","demo-executive",january,count,4m,new('F',64)),
            new("PAPER_DEMO","demo-executive",february,cost,98.76m,new('1',64)),
            new("PAPER_DEMO","demo-executive",february,count,0m,new('2',64))
        ];
        return RacSyntheticExecutiveReportReconciliation.Build(request,primary,review).Package;
    }
}