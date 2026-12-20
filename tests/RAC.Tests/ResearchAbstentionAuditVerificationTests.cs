using RAC.Application;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RAC.Tests;

public sealed class ResearchAbstentionAuditVerificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Input = Encoding.UTF8.GetBytes("{\"BaselineProbability\":0.5,\"Observations\":[]}");

    private static byte[] Report(DateTimeOffset evaluated) =>
        JsonSerializer.SerializeToUtf8Bytes(ResearchAbstentionAudit.Evaluate(Input, evaluated),
            new JsonSerializerOptions { WriteIndented = true });

    [Fact]
    public void Exact_replay_is_consistent_but_never_authorizes_trading()
    {
        var result = ResearchAbstentionAuditVerification.Verify(Input, Report(Now), Now);
        Assert.True(result.Consistent);
        Assert.Equal("OFFLINE_REPLAY_CONSISTENT_NOT_AUTHENTICATED", result.Reason);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Changed_input_bytes_are_rejected_even_with_same_semantics()
    {
        var changed = Input.Concat(new byte[]{32}).ToArray();
        Assert.False(ResearchAbstentionAuditVerification.Verify(changed, Report(Now), Now).Consistent);
    }

    [Theory]
    [InlineData("TradingAuthorized")]
    [InlineData("Abstain")]
    [InlineData("Reasons")]
    [InlineData("InputSha256")]
    [InlineData("Extra")]
    public void Forged_report_is_rejected(string field)
    {
        var node = JsonNode.Parse(Report(Now))!.AsObject();
        switch (field)
        {
            case "TradingAuthorized": node[field] = true; break;
            case "Abstain": node["Decision"]![field] = false; break;
            case "Reasons": node["Decision"]![field] = new JsonArray(); break;
            case "InputSha256": node[field] = new string('0',64); break;
            default: node[field] = true; break;
        }
        var result = ResearchAbstentionAuditVerification.Verify(Input,
            Encoding.UTF8.GetBytes(node.ToJsonString()), Now);
        Assert.False(result.Consistent);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Future_report_is_rejected()
        => Assert.False(ResearchAbstentionAuditVerification.Verify(Input, Report(Now.AddSeconds(1)), Now).Consistent);

    [Fact]
    public void Duplicated_nested_field_is_rejected()
    {
        var duplicate = Encoding.UTF8.GetString(Report(Now)).Replace("\"Abstain\": true,", "\"Abstain\": true, \"Abstain\": true,");
        Assert.False(ResearchAbstentionAuditVerification.Verify(Input, Encoding.UTF8.GetBytes(duplicate), Now).Consistent);
    }

    [Fact]
    public void Invalid_and_oversized_report_are_rejected()
    {
        Assert.False(ResearchAbstentionAuditVerification.Verify(Input, Encoding.UTF8.GetBytes("{"), Now).Consistent);
        Assert.False(ResearchAbstentionAuditVerification.Verify(Input, new byte[ResearchAbstentionAuditVerification.MaximumReportBytes+1], Now).Consistent);
    }
}
