using System.Security.Cryptography;
using System.Text.Json;

namespace RAC.Application;

/// <summary>
/// Versioned advisory envelope over the existing agent message contract. The
/// digest binds fields but does not authenticate the sender or authorize work.
/// No transport, persistence, forwarding or execution takes place here.
/// </summary>
public static class RacVersionedAgentEvent
{
    public const int CurrentSchemaVersion = 1;
    private const int MaxInputs = 1000;
    private const int MaxBatchSize = 100;

    public sealed record Envelope(int SchemaVersion, long Sequence, RacAgentMessage Message, string PayloadSha256)
    {
        public bool TradingAuthorized => false;
        public bool ExecutionAuthorized => false;
    }

    public sealed record Batch(IReadOnlyList<Envelope> Events, int DuplicateCount, int DeferredCount)
    {
        public bool ExecutionAuthorized => false;
        public bool TradingAuthorized => false;
    }

    public static Envelope Create(string sender, string recipient, RacMessageKind kind,
        string content, Guid correlationId, long sequence, DateTimeOffset createdUtc)
    {
        if (sequence <= 0 || kind is not (RacMessageKind.TaskRequest or RacMessageKind.Report or RacMessageKind.RiskNotice))
            throw new ArgumentException("Invalid generic event type or sequence.");

        // Keep the existing reporting-line and risk-notice route policy. Custody
        // notices/receipts require their own specialized identity and validation.
        var message = RacAgentCommunication.Create(sender, recipient, kind, content, correlationId, createdUtc);
        // JSON serialization can replace malformed UTF-16 with U+FFFD,
        // producing the same digest for two distinct strings. Reject malformed
        // scalar sequences before canonical serialization instead.
        try { _ = new System.Text.UTF8Encoding(false, true).GetByteCount(message.Content); }
        catch (System.Text.EncoderFallbackException)
        {
            throw new ArgumentException("Event content is not valid Unicode.", nameof(content));
        }
        var identity = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_AGENT_EVENT_ID_V1", Sender = sender, Recipient = recipient,
            Kind = kind.ToString(), CorrelationId = correlationId, Sequence = sequence
        }));
        message = message with { Id = new Guid(identity.AsSpan(0, 16)) };
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = "RAC_AGENT_EVENT_PAYLOAD_V1", CurrentSchemaVersion, Sequence = sequence,
            message.Id, message.CorrelationId, message.Sender, message.Recipient, Kind = message.Kind.ToString(),
            message.Content, message.CreatedUtc
        })));
        return new(CurrentSchemaVersion, sequence, message, digest);
    }

    public static RacAgentMessage Validate(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.SchemaVersion != CurrentSchemaVersion || envelope.Message is null ||
            envelope.Message.CreatedUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("Invalid version or canonical event timestamp.", nameof(envelope));

        var message = envelope.Message;
        var expected = Create(message.Sender, message.Recipient, message.Kind, message.Content,
            message.CorrelationId, envelope.Sequence, message.CreatedUtc);
        if (message.Id != expected.Message.Id ||
            !string.Equals(envelope.PayloadSha256, expected.PayloadSha256, StringComparison.Ordinal))
            throw new ArgumentException("Event identity or digest mismatch.", nameof(envelope));
        return message;
    }

    public static Batch SelectForRecipient(string recipient, IReadOnlyList<Envelope> events, int maxBatch)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (!RacOrganization.All.Any(x => x.Id == recipient) ||
            maxBatch is < 1 or > MaxBatchSize || events.Count > MaxInputs)
            throw new ArgumentException("Invalid event selection boundary.");

        var distinct = new Dictionary<Guid, Envelope>();
        var duplicateCount = 0;
        foreach (var envelope in events)
        {
            if (envelope?.Message is null)
                throw new ArgumentException("Invalid event.", nameof(events));
            // No cross-recipient data, counts or forwarding in the returned batch.
            if (envelope.Message.Recipient != recipient)
                continue;

            var message = Validate(envelope);
            if (distinct.TryGetValue(message.Id, out var prior))
            {
                if (prior.PayloadSha256 != envelope.PayloadSha256 || prior.Message != message ||
                    prior.Sequence != envelope.Sequence)
                    throw new InvalidOperationException("Conflicting event identity.");
                duplicateCount++;
                continue;
            }
            distinct.Add(message.Id, envelope);
        }

        // Risk notices have priority; order is deterministic within streams
        // (sender, recipient, correlation, kind). No cross-stream causal claim.
        var chosen = distinct.Values
            .OrderBy(x => x.Message.Kind == RacMessageKind.RiskNotice ? 0 : 1)
            .ThenBy(x => x.Message.Sender, StringComparer.Ordinal)
            .ThenBy(x => x.Message.CorrelationId)
            .ThenBy(x => x.Message.Kind)
            .ThenBy(x => x.Sequence)
            .Take(maxBatch)
            .ToArray();
        return new(Array.AsReadOnly(chosen), duplicateCount, distinct.Count - chosen.Length);
    }
}
