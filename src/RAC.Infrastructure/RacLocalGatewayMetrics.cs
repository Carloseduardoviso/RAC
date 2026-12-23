using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace RAC.Infrastructure;

/// <summary>Bounded, in-process observations of completed local gateway calls.
/// No exporter or collector is registered here. Transport policy remains independent.
/// </summary>
internal static class RacLocalGatewayMetrics
{
    private static readonly Meter Meter = new("RAC.LocalOllamaGateway", "1.0");
    private static readonly Counter<long> Attempts = Meter.CreateCounter<long>(
        "rac.local_gateway.attempts", "{attempt}", "Completed local gateway invocation attempts, including rejected calls.");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
        "rac.local_gateway.duration", "ms", "Elapsed time for completed local gateway attempts.");
    private static readonly Counter<long> InputTokens = Meter.CreateCounter<long>(
        "rac.local_gateway.input_tokens", "{token}", "Validated provider-reported local input tokens for successful responses.");
    private static readonly Counter<long> OutputTokens = Meter.CreateCounter<long>(
        "rac.local_gateway.output_tokens", "{token}", "Validated provider-reported local output tokens for successful responses.");
    private static readonly Counter<long> ExternalTokens = Meter.CreateCounter<long>(
        "rac.local_gateway.external_tokens", "{token}", "Gateway contract: no external provider or paid token fallback. Not server egress attestation.");

    internal static void Record(bool checklist, string? status, TimeSpan duration, int? input, int? output)
    {
        var outcome = status switch
        {
            "SUCCESS" => "success",
            "CANCELLED" => "cancelled",
            "MODEL_DENIED" => "model_denied",
            "PROMPT_DENIED" => "prompt_denied",
            "BUSY" => "busy",
            "MODEL_UNVERIFIED" => "model_unverified",
            "INVALID_RESPONSE" => "invalid_response",
            "TIMEOUT" => "timeout",
            "UNAVAILABLE" => "unavailable",
            _ => "unexpected_error"
        };
        // The only labels are literals chosen from finite sets, never caller or
        // provider data. A malicious listener throwing cannot alter gateway behavior.
        var tags = new TagList
        {
            { "protocol", checklist ? "checklist" : "generic" },
            { "outcome", outcome }
        };
        try { Attempts.Add(1, tags); } catch { }
        try { Duration.Record(duration.TotalMilliseconds, tags); } catch { }
        // Zero reflects the local-only transport contract, not a measurement of
        // the Ollama host's outbound connections or billing records.
        try { ExternalTokens.Add(0, tags); } catch { }
        if (status == "SUCCESS" && input is >= 0 && output is >= 0)
        {
            try { InputTokens.Add(input.Value, tags); } catch { }
            try { OutputTokens.Add(output.Value, tags); } catch { }
        }
    }
}
