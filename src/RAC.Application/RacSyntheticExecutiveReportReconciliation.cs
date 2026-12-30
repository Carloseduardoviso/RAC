using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Executive = RAC.Application.RacSyntheticExecutiveReport;
using Series = RAC.Application.RacSyntheticExecutiveReportSeries;
using Calendar = RAC.Application.RacExecutiveReportPeriods;

namespace RAC.Application;

/// <summary>Compare two separately declared fictional metric sources before exporting.
/// A matching pair is a consistency check, not proof of real or independent source authenticity.</summary>
public static class RacSyntheticExecutiveReportReconciliation
{
    public sealed record SourceRow(string Environment,string Portfolio,Calendar.Window Period,
        Executive.MetricKey Metric,decimal? Value,string EvidenceSha256);
    public sealed record Result(RacSyntheticExecutiveReportPackage.Export Package,IReadOnlyList<string> Findings,IReadOnlyList<Executive.Observation> Accepted);

    public static Result Build(Series.Request request,IReadOnlyList<SourceRow> primary,IReadOnlyList<SourceRow> review)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(review);
        if (primary.Count > 10_000 || review.Count > 10_000)
            throw new ArgumentException("Fictional reconciliation exceeds the allowed series size.");

        // Reuse the existing series validator before matching rows; never accept foreign scope or malformed metrics.
        var validated = Series.Build(request,primary.Select(AsUnreconciled).ToArray());
        _ = Series.Build(request,review.Select(AsUnreconciled).ToArray());
        var left=primary.ToLookup(x=>(x.Period,x.Metric));
        var right=review.ToLookup(x=>(x.Period,x.Metric));
        var accepted=new List<Executive.Observation>();
        var findings=new List<string>();
        foreach(var period in validated.Periods)
        foreach(var key in request.Expected.OrderBy(x=>x.Category.ToString(),StringComparer.Ordinal)
                    .ThenBy(x=>x.Name,StringComparer.Ordinal))
        {
            var a=left[(period.Period,key)].ToArray();
            var b=right[(period.Period,key)].ToArray();
            var label=key.Name+":"+period.Period.StartInclusive.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            if(a.Length>1||b.Length>1){findings.Add("DUPLICATE_SOURCE:"+label);continue;}
            if(a.Length==0||b.Length==0){findings.Add("MISSING_SOURCE:"+label);continue;}
            if(a[0].Value is not decimal av || b[0].Value is not decimal bv)
            {findings.Add("UNKNOWN_VALUE:"+label);continue;}
            if(av!=bv){findings.Add("VALUE_MISMATCH:"+label);continue;}
            if(a[0].EvidenceSha256==b[0].EvidenceSha256)
            {findings.Add("SAME_EVIDENCE:"+label);continue;}
            var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema="RAC_FICTIONAL_METRIC_PAIR_V1",request.Environment,request.Portfolio,
                period.Period,Metric=key,Value=av.ToString("G29",CultureInfo.InvariantCulture),
                Primary=a[0].EvidenceSha256,Review=b[0].EvidenceSha256
            })));
            accepted.Add(new(request.Environment,request.Portfolio,period.Period,key,av,true,digest));
        }
        var package=RacSyntheticExecutiveReportPackage.Build(request,accepted);
        return new(package,Array.AsReadOnly(findings.ToArray()),package.Zip is null?Array.Empty<Executive.Observation>():accepted.AsReadOnly());
    }

    private static Executive.Observation AsUnreconciled(SourceRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new(row.Environment,row.Portfolio,row.Period,row.Metric,row.Value,false,row.EvidenceSha256);
    }
}