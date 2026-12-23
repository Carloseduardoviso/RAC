using System.Diagnostics;
using System.Diagnostics.Metrics;
using RAC.Infrastructure;

namespace RAC.Tests;

[CollectionDefinition("Stage13GatewayObservation", DisableParallelization = true)]
public sealed class Stage13GatewayObservationCollection { }

[Collection("Stage13GatewayObservation")]
public sealed class RacLocalGatewayObservationTests
{
    [Fact]
    public void CollectsExistingGatewayInstrumentsWithoutClaimingAttestationOrCost()
    {
        using var observation = new RacLocalGatewayObservation();
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.FromMilliseconds(12.5), 3, 1);
        RacLocalGatewayMetrics.Record(false, "TIMEOUT", TimeSpan.FromMilliseconds(50), null, null);
        var snapshot = observation.Read();
        Assert.Equal("AGGREGATE_RECONCILED", snapshot.Status);
        Assert.False(snapshot.SourceAuthenticated);
        Assert.False(snapshot.ExternalEgressAttested);
        Assert.False(snapshot.ExecutionAuthorized);
        Assert.False(snapshot.TradingAuthorized);
        Assert.Null(snapshot.ObservedMonetaryCost);
        var accepted = Assert.Single(snapshot.Rows, x => x.Protocol == "checklist");
        Assert.Equal("success", accepted.Outcome);
        Assert.Equal(1, accepted.Attempts);
        Assert.Equal(1, accepted.DurationSamples);
        Assert.Equal(12.5, accepted.DurationMilliseconds);
        Assert.Equal(3, accepted.InputTokens);
        Assert.Equal(1, accepted.OutputTokens);
        Assert.Equal(1, accepted.ExternalZeroSamples);
        var denied = Assert.Single(snapshot.Rows, x => x.Protocol == "generic");
        Assert.Equal("timeout", denied.Outcome);
        Assert.Equal(0, denied.InputTokens);
        Assert.Equal(0, denied.OutputTokens);
        Assert.Contains("GATEWAY_FAILURE_OBSERVED", snapshot.Reasons);
        var output = Assert.IsType<string>(snapshot.PrometheusText);
        Assert.Contains("rac_local_gateway_attempts_total{protocol=\"checklist\",outcome=\"success\"} 1\n", output);
        Assert.Contains("rac_local_gateway_duration_milliseconds_sum{protocol=\"checklist\",outcome=\"success\"} 12.5\n", output);
        Assert.DoesNotContain("MODEL", output);
    }

    [Fact]
    public void EmptyObservationDoesNotGenerateZeroCostOrHealthyMetrics()
    {
        using var observation = new RacLocalGatewayObservation();
        var snapshot = observation.Read();
        Assert.Equal("NO_OBSERVATIONS", snapshot.Status);
        Assert.Empty(snapshot.Rows);
        Assert.Null(snapshot.PrometheusText);
        Assert.Null(snapshot.ObservedMonetaryCost);
    }

    [Fact]
    public void UnexpectedStatusIsFiniteAndFlaggedWithoutLeakingRawStatus()
    {
        using var observation = new RacLocalGatewayObservation();
        RacLocalGatewayMetrics.Record(false, "synthetic-secret-status", TimeSpan.FromMilliseconds(4), null, null);
        var snapshot = observation.Read();
        Assert.Equal("AGGREGATE_RECONCILED", snapshot.Status);
        Assert.Equal("unexpected_error", Assert.Single(snapshot.Rows).Outcome);
        Assert.Contains("GATEWAY_FAILURE_OBSERVED", snapshot.Reasons);
        Assert.DoesNotContain("synthetic-secret-status", Assert.IsType<string>(snapshot.PrometheusText));
    }

    [Fact]
    public void MissingSuccessTokenPairPreventsACompleteAggregate()
    {
        using var observation = new RacLocalGatewayObservation();
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.FromMilliseconds(8), null, null);
        var snapshot = observation.Read();
        Assert.Equal("INCOMPLETE_AGGREGATE", snapshot.Status);
        Assert.Contains("MEASUREMENT_COUNTS_MISMATCH", snapshot.Reasons);
        Assert.Null(snapshot.PrometheusText);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(90000000)]
    public void OutOfBoundsDurationRejectsAggregate(double milliseconds)
    {
        using var observation = new RacLocalGatewayObservation();
        RacLocalGatewayMetrics.Record(false, "TIMEOUT", TimeSpan.FromMilliseconds(milliseconds), null, null);
        var snapshot = observation.Read();
        Assert.Equal("INVALID_MEASUREMENT", snapshot.Status);
        Assert.Null(snapshot.PrometheusText);
    }

    [Fact]
    public void UnexpectedInstrumentFromSameNamedMeterIsRejectedAndNeverExposed()
    {
        using var observation = new RacLocalGatewayObservation();
        using var spoof = new Meter("RAC.LocalOllamaGateway", "1.0");
        var foreign = spoof.CreateCounter<long>("synthetic-sensitive-name", "bytes");
        foreign.Add(4, new KeyValuePair<string, object?>("origin", "synthetic-sensitive-value"));
        var snapshot = observation.Read();
        Assert.Equal("INVALID_MEASUREMENT", snapshot.Status);
        Assert.Contains("INSTRUMENT_CONTRACT_MISMATCH", snapshot.Reasons);
        Assert.Null(snapshot.PrometheusText);
        Assert.Empty(snapshot.Rows);
    }

    [Fact]
    public void DuplicateInstrumentCannotSilentlyDoubleCount()
    {
        // Ensure the genuine instrument exists before the second publisher.
        RacLocalGatewayMetrics.Record(false, "TIMEOUT", TimeSpan.Zero, null, null);
        using var observation = new RacLocalGatewayObservation();
        using var spoof = new Meter("RAC.LocalOllamaGateway", "1.0");
        var duplicate = spoof.CreateCounter<long>("rac.local_gateway.attempts", "{attempt}");
        duplicate.Add(1, new TagList { { "protocol", "generic" }, { "outcome", "success" } });
        Assert.Equal("INVALID_MEASUREMENT", observation.Read().Status);
        Assert.Null(observation.Read().PrometheusText);
    }

    [Fact]
    public void ConcurrentCallsAreCountedAndSnapshotsAreImmutable()
    {
        using var observation = new RacLocalGatewayObservation();
        Parallel.For(0, 200, _ => RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.FromMilliseconds(2), 5, 2));
        var snapshot = observation.Read();
        Assert.Equal("AGGREGATE_RECONCILED", snapshot.Status);
        var row = Assert.Single(snapshot.Rows);
        Assert.Equal(200, row.Attempts);
        Assert.Equal(400, row.DurationMilliseconds);
        Assert.Equal(1000, row.InputTokens);
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 1, 1);
        Assert.Equal(200, row.Attempts);
        Assert.Equal(201, Assert.Single(observation.Read().Rows).Attempts);
    }

    [Fact]
    public void DisposalEndsObservationAndSuppressesEmission()
    {
        var observation = new RacLocalGatewayObservation();
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 1, 1);
        observation.Dispose();
        RacLocalGatewayMetrics.Record(true, "SUCCESS", TimeSpan.Zero, 1, 1);
        var read = observation.Read();
        Assert.Equal("OBSERVATION_CLOSED", read.Status);
        Assert.Null(read.PrometheusText);
        Assert.Equal(1, Assert.Single(read.Rows).Attempts);
    }
}
