using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text;

namespace RAC.Infrastructure;

/// <summary>
/// Explicitly scoped in-process diagnostic of the existing local gateway meter.
/// A reconciled aggregate is not per-call correlation, source authentication,
/// proof of external egress, billing, model quality, or authorization.
/// No registration, network, persistence, host inspection, or exporter.
/// </summary>
internal sealed class RacLocalGatewayObservation : IDisposable
{
    private const string MeterName = "RAC.LocalOllamaGateway";
    private const string MeterVersion = "1.0";
    private const long MaxSamples = 1_000_000_000;
    private const double MaxDurationMs = 86_400_000;
    private const long MaxTokensPerMeasurement = 1_000_000;
    private static readonly string[] Protocols = ["generic", "checklist"];
    private static readonly string[] Outcomes =
    [
        "success", "cancelled", "model_denied", "prompt_denied", "busy",
        "model_unverified", "invalid_response", "timeout", "unavailable", "unexpected_error"
    ];

    private enum Metric { Attempts, Duration, InputTokens, OutputTokens, ExternalZero }
    private readonly object sync = new();
    private readonly MeterListener listener = new();
    private readonly Instrument?[] instruments = new Instrument?[5];
    private readonly Accumulator[,] rows = new Accumulator[2, 10];
    private bool contractMismatch, invalidMeasurement, disposed;

    private sealed class Accumulator
    {
        internal long Attempts, DurationSamples, InputSamples, OutputSamples, ExternalZeroSamples;
        internal long InputTokens, OutputTokens;
        internal double DurationMilliseconds;
        internal bool Observed => Attempts != 0 || DurationSamples != 0 || InputSamples != 0 ||
            OutputSamples != 0 || ExternalZeroSamples != 0;
    }

    internal sealed record Row(string Protocol, string Outcome, long Attempts, long DurationSamples,
        double DurationMilliseconds, long InputSamples, long OutputSamples, long InputTokens,
        long OutputTokens, long ExternalZeroSamples);

    internal sealed record Snapshot(string Status, IReadOnlyList<Row> Rows,
        IReadOnlyList<string> Reasons, string? PrometheusText)
    {
        public bool SourceAuthenticated => false;
        public bool ExternalEgressAttested => false;
        public decimal? ObservedMonetaryCost => null;
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    internal RacLocalGatewayObservation()
    {
        for (var p = 0; p < Protocols.Length; p++)
            for (var o = 0; o < Outcomes.Length; o++)
                rows[p, o] = new();
        listener.InstrumentPublished = OnPublished;
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            OnLong(instrument, value, tags));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            OnDuration(instrument, value, tags));
        listener.Start();
    }

    private void OnPublished(Instrument instrument, MeterListener owner)
    {
        if (instrument.Meter.Name != MeterName) return;
        lock (sync)
        {
            if (disposed) return;
            if (instrument.Meter.Version != MeterVersion ||
                !TryMetric(instrument, out var metric))
            {
                contractMismatch = true;
                return;
            }
            var index = (int)metric;
            if (instruments[index] is not null)
            {
                if (!ReferenceEquals(instruments[index], instrument)) contractMismatch = true;
                return;
            }
            // A second publisher of any contract instrument invalidates the
            // observation rather than allowing silent double counts.
            instruments[index] = instrument;
            owner.EnableMeasurementEvents(instrument);
        }
    }

    private static bool TryMetric(Instrument instrument, out Metric metric)
    {
        metric = instrument.Name switch
        {
            "rac.local_gateway.attempts" => Metric.Attempts,
            "rac.local_gateway.duration" => Metric.Duration,
            "rac.local_gateway.input_tokens" => Metric.InputTokens,
            "rac.local_gateway.output_tokens" => Metric.OutputTokens,
            "rac.local_gateway.external_tokens" => Metric.ExternalZero,
            _ => (Metric)(-1)
        };
        return metric switch
        {
            Metric.Attempts => instrument is Counter<long> && instrument.Unit == "{attempt}",
            Metric.Duration => instrument is Histogram<double> && instrument.Unit == "ms",
            Metric.InputTokens or Metric.OutputTokens or Metric.ExternalZero =>
                instrument is Counter<long> && instrument.Unit == "{token}",
            _ => false
        };
    }

    private bool TryRow(Instrument instrument, ReadOnlySpan<KeyValuePair<string, object?>> tags,
        out Metric metric, out Accumulator target, out bool success)
    {
        target = null!;
        success = false;
        if (!TryMetric(instrument, out metric) || !ReferenceEquals(instruments[(int)metric], instrument) ||
            tags.Length != 2)
            return false;
        var protocol = -1;
        var outcome = -1;
        foreach (var tag in tags)
        {
            if (tag.Value is not string value) return false;
            if (tag.Key == "protocol" && protocol == -1)
            {
                protocol = Array.IndexOf(Protocols, value);
                if (protocol == -1) return false;
            }
            else if (tag.Key == "outcome" && outcome == -1)
            {
                outcome = Array.IndexOf(Outcomes, value);
                if (outcome == -1) return false;
            }
            else return false;
        }
        if (protocol < 0 || outcome < 0) return false;
        target = rows[protocol, outcome];
        success = outcome == 0;
        return true;
    }

    private void OnLong(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        lock (sync)
        {
            if (disposed || contractMismatch || invalidMeasurement) return;
            if (!TryRow(instrument, tags, out var metric, out var target, out var success))
            {
                invalidMeasurement = true;
                return;
            }
            switch (metric)
            {
                case Metric.Attempts when value == 1 && target.Attempts < MaxSamples:
                    target.Attempts++;
                    break;
                case Metric.InputTokens when success && value is >= 0 and <= MaxTokensPerMeasurement &&
                    target.InputSamples < MaxSamples:
                    target.InputSamples++;
                    target.InputTokens += value;
                    break;
                case Metric.OutputTokens when success && value is >= 0 and <= MaxTokensPerMeasurement &&
                    target.OutputSamples < MaxSamples:
                    target.OutputSamples++;
                    target.OutputTokens += value;
                    break;
                case Metric.ExternalZero when value == 0 && target.ExternalZeroSamples < MaxSamples:
                    target.ExternalZeroSamples++;
                    break;
                default:
                    invalidMeasurement = true;
                    break;
            }
        }
    }

    private void OnDuration(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        lock (sync)
        {
            if (disposed || contractMismatch || invalidMeasurement) return;
            if (!TryRow(instrument, tags, out var metric, out var target, out _) || metric != Metric.Duration ||
                !double.IsFinite(value) || value < 0 || value > MaxDurationMs ||
                target.DurationSamples >= MaxSamples)
            {
                invalidMeasurement = true;
                return;
            }
            target.DurationSamples++;
            target.DurationMilliseconds += value;
        }
    }

    internal Snapshot Read()
    {
        lock (sync)
        {
            var result = new List<Row>(20);
            var complete = true;
            var failureObserved = false;
            for (var p = 0; p < Protocols.Length; p++)
                for (var o = 0; o < Outcomes.Length; o++)
                {
                    var x = rows[p, o];
                    if (!x.Observed) continue;
                    var expectedTokens = o == 0 ? x.Attempts : 0;
                    complete &= x.Attempts == x.DurationSamples && x.Attempts == x.ExternalZeroSamples &&
                        x.InputSamples == expectedTokens && x.OutputSamples == expectedTokens;
                    failureObserved |= o != 0 && x.Attempts > 0;
                    result.Add(new(Protocols[p], Outcomes[o], x.Attempts, x.DurationSamples,
                        x.DurationMilliseconds, x.InputSamples, x.OutputSamples, x.InputTokens,
                        x.OutputTokens, x.ExternalZeroSamples));
                }
            // Independent callbacks may be in flight, so count mismatch is not
            // necessarily a fault; it must not produce a falsely complete export.
            var reasons = new List<string>(4);
            if (contractMismatch) reasons.Add("INSTRUMENT_CONTRACT_MISMATCH");
            if (invalidMeasurement) reasons.Add("MEASUREMENT_VALUE_OR_TAG_INVALID");
            if (!complete) reasons.Add("MEASUREMENT_COUNTS_MISMATCH");
            if (failureObserved) reasons.Add("GATEWAY_FAILURE_OBSERVED");
            var status = disposed ? "OBSERVATION_CLOSED" :
                contractMismatch || invalidMeasurement ? "INVALID_MEASUREMENT" :
                result.Count == 0 ? "NO_OBSERVATIONS" :
                !complete ? "INCOMPLETE_AGGREGATE" : "AGGREGATE_RECONCILED";
            return new(status, result.AsReadOnly(), reasons.AsReadOnly(),
                status == "AGGREGATE_RECONCILED" ? Render(result) : null);
        }
    }

    private static string Render(IReadOnlyList<Row> rows)
    {
        // Only finite predefined labels. External zero samples are observations
        // of the gateway contract, not proof of actual egress or monetary cost.
        var builder = new StringBuilder();
        foreach (var row in rows)
        {
            var labels = "{protocol=\"" + row.Protocol + "\",outcome=\"" + row.Outcome + "\"}";
            void Sample(string key, string value) => builder.Append(key).Append(labels).Append(' ').Append(value).Append('\n');
            Sample("rac_local_gateway_attempts_total", row.Attempts.ToString(CultureInfo.InvariantCulture));
            Sample("rac_local_gateway_duration_milliseconds_count", row.DurationSamples.ToString(CultureInfo.InvariantCulture));
            Sample("rac_local_gateway_duration_milliseconds_sum", row.DurationMilliseconds.ToString("R", CultureInfo.InvariantCulture));
            Sample("rac_local_gateway_input_tokens_total", row.InputTokens.ToString(CultureInfo.InvariantCulture));
            Sample("rac_local_gateway_output_tokens_total", row.OutputTokens.ToString(CultureInfo.InvariantCulture));
            Sample("rac_local_gateway_external_zero_samples_total", row.ExternalZeroSamples.ToString(CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
        }
        listener.Dispose();
    }
}
