using System.Globalization;

namespace RAC.Infrastructure;

/// <summary>Aggregate descriptive Prometheus exposition, no control or execution.</summary>
public static class RacHostPrometheusDocument
{
    public static IReadOnlyList<string> Render(byte[] document,DateTimeOffset now)
    {
        var reading=RacHostTelemetryDocument.Decode(document,now,TimeSpan.FromMinutes(2));
        var lines=new List<string>();
        AddMetric("cpu",reading.CpuPercent);
        AddMetric("ram",reading.RamPercent);
        AddMetric("storage",reading.StoragePercent);
        lines.Add("rac_host_collection_timestamp_seconds "+
            reading.ObservedUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        return Array.AsReadOnly(lines.ToArray());

        void AddMetric(string metric,decimal? value)
        {
            lines.Add("rac_host_metric_available{metric=\""+metric+"\"} "+(value.HasValue?"1":"0"));
            if(value.HasValue)
                lines.Add("rac_host_"+metric+"_percent "+value.Value.ToString(CultureInfo.InvariantCulture));
        }
    }
}
