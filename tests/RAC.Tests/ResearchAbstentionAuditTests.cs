using RAC.Application;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionAuditTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Calibrated_but_untrusted_evidence_never_grants_review_or_trading()
    {
        var rows = Enumerable.Range(0, 40).Select(i =>
            new ResearchForecastCalibration.Observation(Now.AddDays(i-50), Now.AddDays(i-49),
                i%2==0 ? .9m : .1m, i%2==0, true, true)).ToArray();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new ResearchAbstentionAudit.Input
        { BaselineProbability = .5m, Observations = rows });
        var report = ResearchAbstentionAudit.Evaluate(bytes, Now);
        Assert.True(report.Calibration.ResearchReviewEligible);
        Assert.True(report.Decision.Abstain);
        Assert.False(report.TradingAuthorized);
        Assert.False(report.Decision.TradingAuthorized);
        Assert.Contains("INDEPENDENT_RISK_REVIEW_REQUIRED", report.Decision.Reasons);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), report.InputSha256);
        Assert.Equal(Now, report.EvaluatedUtc);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"BaselineProbability\":0.5,\"Observations\":null}")]
    [InlineData("{\"BaselineProbability\":0.5,\"BaselineProbability\":0.9,\"Observations\":[]}")]
    [InlineData("{\"BaselineProbability\":0.5,\"Observations\":[],\"TradingAuthorized\":true}")]
    [InlineData("{\"BaselineProbability\":0.5,\"Observations\":[null]}")]
    [InlineData("{\"BaselineProbability\":0.5,\"Observations\":[{\"Probability\":0.9}]}")]
    public void Invalid_or_ambiguous_input_fails_closed(string json)
        => Assert.Throws<InvalidDataException>(() => ResearchAbstentionAudit.Evaluate(Encoding.UTF8.GetBytes(json), Now));

    [Fact]
    public void Empty_or_oversized_input_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => ResearchAbstentionAudit.Evaluate([], Now));
        Assert.Throws<InvalidDataException>(() => ResearchAbstentionAudit.Evaluate(new byte[ResearchAbstentionAudit.MaximumBytes+1], Now));
    }

    [Fact]
    public void Empty_observations_produce_blocked_report()
    {
        var bytes = Encoding.UTF8.GetBytes("{\"BaselineProbability\":0.5,\"Observations\":[]}");
        var report = ResearchAbstentionAudit.Evaluate(bytes, Now);
        Assert.True(report.Decision.Abstain);
        Assert.Contains("INSUFFICIENT_OUT_OF_SAMPLE_OBSERVATIONS", report.Decision.Reasons);
        Assert.False(report.TradingAuthorized);
    }
}
