using RAC.Infrastructure;
using Xunit;

public sealed class RacHostPrometheusDocumentTests
{
    private static readonly DateTimeOffset Now = new(2026,12,28,12,0,0,TimeSpan.Zero);

    [Fact]
    public void KnownZeroAndUnknownMetricAreDistinct()
    {
        var reading=new RacResourceHostReading("windows-host-physical",Now.AddSeconds(-1),0,57.25m,null);
        var lines=RacHostPrometheusDocument.Render(RacHostTelemetryDocument.Encode(reading),Now);
        Assert.Contains("rac_host_cpu_percent 0",lines);
        Assert.Contains("rac_host_ram_percent 57.25",lines);
        Assert.DoesNotContain(lines,x=>x.StartsWith("rac_host_storage_percent "));
        Assert.Contains("rac_host_metric_available{metric=\"storage\"} 0",lines);
        Assert.Contains("rac_host_metric_available{metric=\"cpu\"} 1",lines);
        Assert.Contains("rac_host_collection_timestamp_seconds "+reading.ObservedUtc.ToUnixTimeSeconds(),lines);
    }

    [Fact]
    public void InvalidOrStaleInputDoesNotProduceMetrics()
    {
        var stale=new RacResourceHostReading("windows-host-physical",Now.AddMinutes(-3),15,42,60);
        Assert.Throws<ArgumentException>(()=>RacHostPrometheusDocument.Render(RacHostTelemetryDocument.Encode(stale),Now));
        Assert.Throws<ArgumentException>(()=>RacHostPrometheusDocument.Render([0],Now));
    }

    [Fact]
    public void AllKnownFieldsProduceOnlyAggregateMetrics()
    {
        var reading=new RacResourceHostReading("windows-host-physical",Now,12,34,56);
        var lines=RacHostPrometheusDocument.Render(RacHostTelemetryDocument.Encode(reading),Now);
        Assert.Equal(7,lines.Count);
        Assert.All(lines,line=>Assert.StartsWith("rac_host_",line));
        Assert.Contains("rac_host_storage_percent 56",lines);
    }
}
