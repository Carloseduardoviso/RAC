using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Calendar = RAC.Application.RacExecutiveReportPeriods;
using Executive = RAC.Application.RacSyntheticExecutiveReport;

namespace RAC.Application;

/// <summary>Composes closed report periods and fictional report exports in memory.
/// All periods must be complete before any series CSV is returned.</summary>
public static class RacSyntheticExecutiveReportSeries
{
    public sealed record Request(string Mode, string Environment, string Portfolio,
        Calendar.Cadence Frequency, DateOnly AsOfExclusive, int PeriodCount,
        IReadOnlyList<Executive.MetricKey> Expected);
    public sealed record PeriodSummary(Calendar.Window Period, string Status,
        IReadOnlyList<string> Findings, string EvidenceSha256);
    public sealed record Report(string Status, string? Csv, IReadOnlyList<PeriodSummary> Periods, string EvidenceSha256)
    {
        public bool RealDataVerified => false;
        public bool ReportDelivered => false;
        public bool TradingAuthorized => false;
        public bool ScheduleCreated => false;
    }

    public static Report Build(Request request, IReadOnlyList<Executive.Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(observations);
        if (observations.Count > 10_000 || request.Expected is null)
            throw new ArgumentException("Invalid fictional report series scope.");
        var calendar = Calendar.Build(request.Frequency, request.AsOfExclusive, request.PeriodCount);
        var byPeriod = calendar.Windows.ToDictionary(x => x, _ => new List<Executive.Observation>());
        foreach (var observation in observations)
        {
            if (observation is null || observation.Period is null ||
                observation.Environment != request.Environment || observation.Portfolio != request.Portfolio ||
                !byPeriod.TryGetValue(observation.Period, out var group))
                throw new ArgumentException("Observation is outside the selected fictional series.");
            group.Add(observation);
        }

        var summaries = new List<PeriodSummary>(calendar.Windows.Count);
        var csv = new StringBuilder();
        bool complete = true;
        foreach (var window in calendar.Windows)
        {
            var report = Executive.Build(new(request.Mode, request.Environment, request.Portfolio, window, request.Expected),
                byPeriod[window]);
            summaries.Add(new(window, report.Status, report.Findings, report.EvidenceSha256));
            if (report.Csv is null)
            {
                complete = false;
                continue;
            }
            if (csv.Length == 0) csv.Append(report.Csv);
            else csv.Append(report.Csv.AsSpan(report.Csv.IndexOf('\n') + 1));
        }
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_SYNTHETIC_EXECUTIVE_REPORT_SERIES_V1",
            request.Mode,
            request.Environment,
            request.Portfolio,
            request.Frequency,
            request.AsOfExclusive,
            Periods = summaries.Select(x => new { x.Period, x.EvidenceSha256 })
        })));
        return new(complete ? "DECLARED_SERIES_ONLY" : "EVIDENCE_INCOMPLETE",
            complete ? csv.ToString() : null, Array.AsReadOnly(summaries.ToArray()), digest);
    }
}
