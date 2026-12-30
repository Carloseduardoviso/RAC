using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>Offline CSV rendering of predeclared fictional reconciled metrics.
/// No retrieval, persistence, notifications, trading or assertion of actual reconciliation.</summary>
public static class RacSyntheticExecutiveReport
{
    public enum Category { Operations,Risks,Incidents,Strategies,Learning,Assets,Costs,Distributions,Goals,Taxes }
    public sealed record MetricKey(Category Category,string Name,string Unit);
    public sealed record Request(string Mode,string Environment,string Portfolio,RacExecutiveReportPeriods.Window Period,
        IReadOnlyList<MetricKey> Expected);
    public sealed record Observation(string Environment,string Portfolio,RacExecutiveReportPeriods.Window Period,
        MetricKey Metric,decimal? Value,bool Reconciled,string EvidenceSha256);
    public sealed record Report(string Status,string? Csv,IReadOnlyList<string> Findings,string EvidenceSha256)
    {
        public bool RealDataVerified=>false;
        public bool ReportDelivered=>false;
        public bool TradingAuthorized=>false;
        public bool NotificationsAuthorized=>false;
    }

    public static Report Build(Request request,IReadOnlyList<Observation> observations)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(observations);
        if(request.Mode!="SYNTHETIC_ONLY"||request.Environment is not ("PAPER_DEMO" or "TRAINING_DEMO")||
            !DemoId(request.Portfolio)||request.Period is null||request.Period.StartInclusive==default||
            request.Period.EndExclusive<=request.Period.StartInclusive||
            request.Period.EndExclusive.DayNumber-request.Period.StartInclusive.DayNumber>366||
            request.Expected is null||request.Expected.Count is <1 or >100||observations.Count>1000)
            throw new ArgumentException("Invalid fictional executive report scope.");
        var roster=request.Expected.ToArray();
        if(roster.Any(x=>x is null||!Enum.IsDefined(x.Category)||!DemoId(x.Name)||
            x.Unit is not ("COUNT" or "BRL" or "USD" or "PERCENT" or "INDEX" or "RATIO" or "HOURS" or "KWH"))||
            roster.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=roster.Length)
            throw new ArgumentException("Invalid or ambiguous metric scope.");
        roster=roster.OrderBy(x=>x.Category.ToString(),StringComparer.Ordinal).ThenBy(x=>x.Name,StringComparer.Ordinal).ToArray();
        var known=new List<Observation>();
        foreach(var o in observations)
        {
            if(o is null||o.Environment!=request.Environment||o.Portfolio!=request.Portfolio||o.Period!=request.Period||
                !roster.Contains(o.Metric)||!Digest(o.EvidenceSha256)||o.Value is <-1_000_000_000_000m or >1_000_000_000_000m||
                (o.Metric.Unit=="COUNT"&&o.Value is decimal count&&(count<0||count!=decimal.Truncate(count))))
                throw new ArgumentException("Invalid or out-of-scope fictional observation.");
            known.Add(o);
        }
        var canonical=known.Distinct().OrderBy(x=>x.Metric.Category.ToString(),StringComparer.Ordinal)
            .ThenBy(x=>x.Metric.Name,StringComparer.Ordinal).ThenBy(x=>x.Value).ThenBy(x=>x.Reconciled)
            .ThenBy(x=>x.EvidenceSha256,StringComparer.Ordinal).ToArray();
        var findings=new List<string>();
        var csv=new List<string>{"environment,portfolio,start_inclusive,end_exclusive,category,metric,unit,value,evidence_sha256"};
        foreach(var key in roster)
        {
            var rows=canonical.Where(x=>x.Metric==key).ToArray();
            if(rows.Length!=1){findings.Add((rows.Length==0?"MISSING_METRIC:":"CONFLICTING_METRIC:")+key.Name);continue;}
            var row=rows[0];
            if(!row.Reconciled){findings.Add("UNRECONCILED_METRIC:"+key.Name);continue;}
            if(row.Value is not decimal value){findings.Add("UNKNOWN_METRIC:"+key.Name);continue;}
            csv.Add(string.Join(",",request.Environment,request.Portfolio,
                request.Period.StartInclusive.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
                request.Period.EndExclusive.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
                key.Category.ToString(),key.Name,key.Unit,Number(value),row.EvidenceSha256));
        }
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema="RAC_SYNTHETIC_EXECUTIVE_REPORT_V1",request.Environment,request.Portfolio,request.Period,
            Expected=roster,Known=canonical.Select(o=>new{o.Metric,Value=o.Value is decimal v?Number(v):null,
                o.Reconciled,o.EvidenceSha256})
        })));
        return new(findings.Count==0?"DECLARED_REPORT_ONLY":"EVIDENCE_INCOMPLETE",
            findings.Count==0?string.Join("\n",csv)+"\n":null,Array.AsReadOnly(findings.ToArray()),digest);
    }
    private static string Number(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >='a' and <='z' or >='0' and <='9' or '-');
    private static bool Digest(string? s)=>s is {Length:64}&&s.All(c=>c is >='A' and <='F' or >='0' and <='9');
}
