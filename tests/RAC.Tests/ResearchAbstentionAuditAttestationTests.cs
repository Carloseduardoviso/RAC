using RAC.Application;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionAuditAttestationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Input = Encoding.UTF8.GetBytes("{\"BaselineProbability\":0.5,\"Observations\":[]}");
    private static byte[] Report(byte[] input) =>
        JsonSerializer.SerializeToUtf8Bytes(ResearchAbstentionAudit.Evaluate(input, Now));
    private static string Pin(byte[] key) => Convert.ToHexString(SHA256.HashData(key));
    private static byte[] Sign(RSA rsa, byte[] input, byte[] report) =>
        rsa.SignData(ResearchAbstentionAuditAttestation.SigningPayload(input, report),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pss);

    [Fact]
    public void Pinned_signature_and_replay_pass_but_cannot_authorize_trading()
    {
        using var rsa = RSA.Create(2048);
        var key = rsa.ExportSubjectPublicKeyInfo();
        var report = Report(Input);
        var result = ResearchAbstentionAuditAttestation.Verify(Input, report, key, Sign(rsa,Input,report), Pin(key), Now);
        Assert.True(result.SignatureVerified);
        Assert.True(result.ReplayConsistent);
        Assert.False(result.TradingAuthorized);
    }

    [Theory]
    [InlineData("input")]
    [InlineData("report")]
    [InlineData("signature")]
    [InlineData("pin")]
    [InlineData("coherent")]
    public void Tampering_is_rejected(string target)
    {
        using var rsa = RSA.Create(2048);
        var key = rsa.ExportSubjectPublicKeyInfo();
        var input = Input;
        var report = Report(input);
        var signature = Sign(rsa,input,report);
        var pin = Pin(key);
        switch(target)
        {
            case "input": input = [.. input, 32]; break;
            case "report": report = [.. report, 32]; break;
            case "signature": signature[0] ^= 1; break;
            case "pin": pin = new string('0',64); break;
            case "coherent": input = [.. input, 32]; report = Report(input); break;
        }
        var result = ResearchAbstentionAuditAttestation.Verify(input,report,key,signature,pin,Now);
        Assert.False(result.SignatureVerified);
        Assert.False(result.ReplayConsistent);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Attacker_with_own_key_cannot_replace_independent_pin()
    {
        using var trusted = RSA.Create(2048);
        using var attacker = RSA.Create(2048);
        var report = Report(Input);
        var result = ResearchAbstentionAuditAttestation.Verify(Input,report,
            attacker.ExportSubjectPublicKeyInfo(),Sign(attacker,Input,report),Pin(trusted.ExportSubjectPublicKeyInfo()),Now);
        Assert.False(result.SignatureVerified);
        Assert.Equal("TRUSTED_KEY_PIN_MISMATCH", result.Reason);
    }

    [Fact]
    public void Valid_signature_does_not_make_inconsistent_report_valid()
    {
        using var rsa = RSA.Create(2048);
        var key = rsa.ExportSubjectPublicKeyInfo();
        var report = Encoding.UTF8.GetBytes("{}");
        var result = ResearchAbstentionAuditAttestation.Verify(Input, report, key, Sign(rsa,Input,report), Pin(key), Now);
        Assert.True(result.SignatureVerified);
        Assert.False(result.ReplayConsistent);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Invalid_key_and_wrong_padding_fail()
    {
        var report = Report(Input);
        byte[] badKey = [1,2,3];
        Assert.False(ResearchAbstentionAuditAttestation.Verify(Input,report,badKey,new byte[256],Pin(badKey),Now).SignatureVerified);
        using var rsa = RSA.Create(2048);
        var key = rsa.ExportSubjectPublicKeyInfo();
        var wrong = rsa.SignData(ResearchAbstentionAuditAttestation.SigningPayload(Input,report),
            HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        Assert.False(ResearchAbstentionAuditAttestation.Verify(Input,report,key,wrong,Pin(key),Now).SignatureVerified);
    }
}
