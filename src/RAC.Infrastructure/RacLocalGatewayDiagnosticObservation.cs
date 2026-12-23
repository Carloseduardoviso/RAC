using System.Security.Cryptography;
using System.Text;

namespace RAC.Infrastructure;

/// <summary>Explicitly constructed in-process observer. Exposes only bounded
/// aggregate evidence, never per-call data or proof of billing or source authenticity.</summary>
public sealed class RacLocalGatewayDiagnosticObservation : IDisposable
{
    private readonly RacLocalGatewayObservation observation = new();

    public string? ReadPrometheusText() => observation.Read().PrometheusText;

    public sealed record MeterRow(string Protocol, string Outcome, long Attempts,
        double DurationMillisecondsSum, long LocalInputTokens, long LocalOutputTokens, long ExternalZeroContractSamples);

    public sealed record MeterMeasurements(long Attempts, long Successes, long Failures,
        double MeanDurationMilliseconds, long LocalInputTokens, long LocalOutputTokens,
        long ExternalZeroContractSamples, IReadOnlyList<MeterRow> Rows);

    // No operational resource/cost source is attached. Unknown must not be
    // represented as zero or inferred from duration/token measurements.
    public sealed record UnknownResources
    {
        public string Status => "NOT_COLLECTED";
        public decimal? CpuPercent => null;
        public decimal? GpuPercent => null;
        public decimal? RamPercent => null;
        public decimal? VramPercent => null;
        public decimal? StoragePercent => null;
        public int? QueuedTasks => null;
        public decimal? Joules => null;
        public decimal? MonetaryCost => null;
        public decimal? CostPerTask => null;
    }

    public sealed record Summary(string Status, IReadOnlyList<string> Reasons,
        string? AggregateSha256, MeterMeasurements? ReportedMeterMeasurements)
    {
        public string EvidenceKind => "RAC_LOCAL_GATEWAY_AGGREGATE_V1";
        public string Uncertainty => "PROCESS_AGGREGATE_NOT_PER_CALL";
        public int DeclaredExternalTokensBudget => 0;
        public UnknownResources PhysicalResourcesAndCosts => new();
        public bool SourceAuthenticated => false;
        public bool ExternalEgressAttested => false;
        public bool SemanticTruthVerified => false;
        public bool IndependentReviewVerified => false;
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
        public bool ActivationAuthorized => false;
    }

    public Summary ReadSummary()
    {
        var snapshot = observation.Read();
        if (snapshot.PrometheusText is null)
            return new(snapshot.Status, snapshot.Reasons, null, null);

        // Fingerprint of the exact rendered aggregate, not source attestation
        // or an identifier of a model, account, task or human reviewer.
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot.PrometheusText)));
        var rows = snapshot.Rows.Select(row => new MeterRow(row.Protocol, row.Outcome, row.Attempts,
            row.DurationMilliseconds, row.InputTokens, row.OutputTokens, row.ExternalZeroSamples)).ToArray();
        var attempts = rows.Sum(row => row.Attempts);
        var successes = rows.Where(row => row.Outcome == "success").Sum(row => row.Attempts);
        return new(snapshot.Status, snapshot.Reasons, digest, new(attempts, successes,
            attempts - successes, rows.Sum(row => row.DurationMillisecondsSum) / attempts,
            rows.Sum(row => row.LocalInputTokens), rows.Sum(row => row.LocalOutputTokens),
            rows.Sum(row => row.ExternalZeroContractSamples), Array.AsReadOnly(rows)));
    }

    public void Dispose() => observation.Dispose();
}
