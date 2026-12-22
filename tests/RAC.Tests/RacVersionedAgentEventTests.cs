using RAC.Application;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacVersionedAgentEventTests
{
    private static readonly Guid Correlation = Guid.Parse("9566169a-5f39-49a6-8a4d-c7e92a904122");
    private static readonly DateTimeOffset Time = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static RacVersionedAgentEvent.Envelope Report(long sequence = 1, string content = "Evidence",
        DateTimeOffset? time = null, Guid? correlation = null) =>
        RacVersionedAgentEvent.Create("rebeca", "ana", RacMessageKind.Report, content,
            correlation ?? Correlation, sequence, time ?? Time);

    [Fact]
    public void StableEventIdentitySeparatesLogicalDeduplicationFromPayloadIntegrity()
    {
        var first = Report();
        var retry = Report(time: Time.ToOffset(TimeSpan.FromHours(-4)));
        Assert.Equal(1, first.SchemaVersion);
        Assert.Equal(first.Message.Id, retry.Message.Id);
        Assert.Equal(first.PayloadSha256, retry.PayloadSha256);
        Assert.Equal(64, first.PayloadSha256.Length);
        Assert.Equal(TimeSpan.Zero, retry.Message.CreatedUtc.Offset);
        Assert.NotEqual(Guid.Empty, first.Message.Id);

        var conflict = Report(content: "Different evidence");
        Assert.Equal(first.Message.Id, conflict.Message.Id);
        Assert.NotEqual(first.PayloadSha256, conflict.PayloadSha256);

        var differentDate = Report(time: Time.AddSeconds(1));
        Assert.Equal(first.Message.Id, differentDate.Message.Id);
        Assert.NotEqual(first.PayloadSha256, differentDate.PayloadSha256);
        Assert.NotEqual(first.Message.Id, Report(sequence: 2).Message.Id);
        Assert.NotEqual(first.Message.Id, Report(correlation: Guid.NewGuid()).Message.Id);
        Assert.NotEqual(first.Message.Id, RacVersionedAgentEvent.Create("carlos", "ana",
            RacMessageKind.Report, "Evidence", Correlation, 1, Time).Message.Id);
        Assert.False(first.ExecutionAuthorized);
        Assert.False(first.TradingAuthorized);
    }

    [Fact]
    public void VerifiedMessageIsCompatibleWithExistingStoreContractWithoutStoring()
    {
        var envelope = Report();
        var validated = RacVersionedAgentEvent.Validate(envelope);
        var row = RacAgentMessageStore.Validate(validated);
        Assert.Equal(envelope.Message.Id, row.Id);
        Assert.Equal("rebeca", row.Sender);
        Assert.Equal("ana", row.Recipient);
        Assert.Equal("Evidence", row.Content);
        Assert.Equal(Correlation, row.CorrelationId);
        Assert.Equal(Time, row.CreatedUtc);
    }

    [Fact]
    public void ExistingRouteRulesAndSpecialCustodyFlowCannotBeBypassed()
    {
        Assert.Throws<InvalidOperationException>(() => RacVersionedAgentEvent.Create("daniel", "ana",
            RacMessageKind.Report, "Evidence", Correlation, 1, Time));
        Assert.Throws<InvalidOperationException>(() => RacVersionedAgentEvent.Create("lucas", "ana",
            RacMessageKind.RiskNotice, "Evidence", Correlation, 1, Time));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Create("research-custody-monitor", "ana",
            RacMessageKind.CustodyNotice, "not allowed by generic envelope", Correlation, 1, Time));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Create("research-custody-reader", "ana",
            RacMessageKind.CustodyReceipt, "not allowed by generic envelope", Correlation, 1, Time));
        Assert.Throws<ArgumentException>(() => Report(sequence: 0));
        Assert.Throws<ArgumentException>(() => Report(correlation: Guid.Empty));
        Assert.Throws<ArgumentException>(() => Report(content: ""));
        Assert.Throws<ArgumentException>(() => Report(content: new string('x', 4097)));
    }

    [Fact]
    public void RejectsVersionIdentitySequenceTimeAndContentTampering()
    {
        var original = Report();
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Validate(original with { SchemaVersion = 2 }));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Validate(original with { Sequence = 2 }));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Validate(original with { PayloadSha256 = new string('0', 64) }));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Validate(original with
        {
            Message = original.Message with { Id = Guid.NewGuid() }
        }));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Validate(original with
        {
            Message = original.Message with { Content = "Altered" }
        }));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Validate(original with
        {
            Message = original.Message with { CreatedUtc = Time.AddSeconds(1) }
        }));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Validate(original with
        {
            Message = original.Message with { CreatedUtc = Time.ToOffset(TimeSpan.FromHours(-4)) }
        }));
    }

    [Fact]
    public void BoundedBatchPrioritizesRiskAndOrdersWithinStreamWithoutExposingOtherRecipients()
    {
        var first = Report(1);
        var second = Report(2);
        var risk = RacVersionedAgentEvent.Create("carlos", "ana", RacMessageKind.RiskNotice,
            "Review only", Correlation, 1, Time);
        var other = RacVersionedAgentEvent.Create("daniel", "rebeca", RacMessageKind.Report,
            "Not for Ana", Correlation, 1, Time);
        var events = new[] { second, risk, other, first, first };

        var selected = RacVersionedAgentEvent.SelectForRecipient("ana", events, 2);
        Assert.Equal(new[] { risk.Message.Id, first.Message.Id }, selected.Events.Select(x => x.Message.Id));
        Assert.Equal(1, selected.DuplicateCount);
        Assert.Equal(1, selected.DeferredCount);
        Assert.All(selected.Events, x => Assert.Equal("ana", x.Message.Recipient));
        Assert.False(selected.ExecutionAuthorized);

        var reversed = RacVersionedAgentEvent.SelectForRecipient("ana", events.Reverse().ToArray(), 3);
        Assert.Equal(new[] { risk.Message.Id, first.Message.Id, second.Message.Id }, reversed.Events.Select(x => x.Message.Id));
        Assert.Equal(0, reversed.DeferredCount);
    }

    [Fact]
    public void ConflictingLogicalEventCannotBeSilentlyDeduplicated()
    {
        Assert.Throws<InvalidOperationException>(() => RacVersionedAgentEvent.SelectForRecipient("ana",
            new[] { Report(), Report(content: "Conflicting") }, 10));
        Assert.Throws<InvalidOperationException>(() => RacVersionedAgentEvent.SelectForRecipient("ana",
            new[] { Report(), Report(time: Time.AddSeconds(1)) }, 10));
    }

    [Fact]
    public void RejectsUnknownRecipientOversizedInputAndMalformedSelectedEvent()
    {
        var e = Report();
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.SelectForRecipient("unknown", new[] { e }, 1));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.SelectForRecipient("ana", new[] { e }, 0));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.SelectForRecipient("ana", new[] { e }, 101));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.SelectForRecipient("ana",
            Enumerable.Repeat(e, 1001).ToArray(), 1));
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.SelectForRecipient("ana",
            new[] { e with { PayloadSha256 = new string('0', 64) } }, 1));
    }

    [Fact]
    public void InvalidUnicodeCannotAliasAValidReplacementCharacterInPayloadDigest()
    {
        Assert.Throws<ArgumentException>(() => Report(content: "\uD800"));
        Assert.Throws<ArgumentException>(() => Report(content: "\uDC00"));
        var valid = Report(content: "\uFFFD");
        Assert.Throws<ArgumentException>(() => RacVersionedAgentEvent.Validate(valid with
        {
            Message = valid.Message with { Content = "\uD800" }
        }));
        Assert.Equal("\U0001F600", RacVersionedAgentEvent.Validate(Report(content: "\U0001F600")).Content);
    }

    [Fact]
    public void VersionOneIdentityAndDigestRemainStableAgainstIndependentCanonicalVector()
    {
        var e = Report();
        Assert.Equal(Guid.Parse("f5b90e42-8475-904e-bea1-e1d29b199032"), e.Message.Id);
        Assert.Equal("15FFBFC66795FA22B9D4EC17CDC0855E1F69E77FE163D0255ECB08ADD9A3D727", e.PayloadSha256);
    }
}
