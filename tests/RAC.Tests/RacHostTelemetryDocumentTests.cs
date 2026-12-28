using RAC.Infrastructure;
using Xunit;

public sealed class RacHostTelemetryDocumentTests
{
    private static readonly DateTimeOffset Now = new(2026,12,28,12,0,0,TimeSpan.Zero);

    [Fact]
    public void RoundTripPreservesMissingAndKnownZeroWithoutClaimingAuthorization()
    {
        var input = new RacResourceHostReading("windows-host-physical",Now.AddSeconds(-1),0m,57.3m,null);
        var data = RacHostTelemetryDocument.Encode(input);
        var result = RacHostTelemetryDocument.Decode(data,Now,TimeSpan.FromMinutes(1));
        Assert.Equal(input,result);
        Assert.Equal(0m,result.CpuPercent);
        Assert.Null(result.StoragePercent);
    }

    [Fact]
    public void IncompleteSampleRemainsExplicitlyUnknown()
    {
        var input = new RacResourceHostReading("windows-host-physical",Now,null,null,null);
        Assert.Equal(input,RacHostTelemetryDocument.Decode(RacHostTelemetryDocument.Encode(input),Now,TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void RefusesOldFutureAndDifferentSourceObservations()
    {
        var x = new RacResourceHostReading("windows-host-physical",Now,10,20,30);
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Decode(
            RacHostTelemetryDocument.Encode(x with { ObservedUtc=Now.AddMinutes(-2) }),Now,TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Decode(
            RacHostTelemetryDocument.Encode(x with { ObservedUtc=Now.AddSeconds(1) }),Now,TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Encode(x with {SourceId="other-host"}));
    }

    [Fact]
    public void RefusesOutOfRangeAndMalformedDocument()
    {
        var x = new RacResourceHostReading("windows-host-physical",Now,10,20,30);
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Encode(x with {CpuPercent=101}));
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Encode(x with {RamPercent=-1}));
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Decode(
            System.Text.Encoding.UTF8.GetBytes("{}"),Now,TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Decode(new byte[4097],Now,TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void RefusesDuplicateExtraAndMissingFields()
    {
        var x = new RacResourceHostReading("windows-host-physical",Now,10,20,30);
        var json=System.Text.Encoding.UTF8.GetString(RacHostTelemetryDocument.Encode(x));
        byte[] Bytes(string value)=>System.Text.Encoding.UTF8.GetBytes(value);
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Decode(Bytes(json.Insert(1,"\"extra\":true,")),Now,TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Decode(Bytes(json.Insert(1,"\"cpuPercent\":0,")),Now,TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentException>(()=>RacHostTelemetryDocument.Decode(Bytes(json.Replace("\"cpuPercent\":10,","")),Now,TimeSpan.FromMinutes(1)));
    }
}
