using RAC.Application;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionTrustedRegistryTests
{
    private static readonly DateTimeOffset Now=new(2026,12,20,0,0,0,TimeSpan.Zero);
    private static readonly byte[] Input=Encoding.UTF8.GetBytes("{\"BaselineProbability\":0.5,\"Observations\":[]}");
    private static byte[] Serialize(ResearchAbstentionTrustedRegistry.Snapshot snapshot)=>JsonSerializer.SerializeToUtf8Bytes(snapshot);
    private static string Pin(byte[] registry)=>Convert.ToHexString(SHA256.HashData(registry));

    [Theory]
    [InlineData("valid",true)]
    [InlineData("revoked",false)]
    [InlineData("expired-key",false)]
    [InlineData("future-key",false)]
    [InlineData("expired-snapshot",false)]
    [InlineData("future-snapshot",false)]
    [InlineData("long-snapshot",false)]
    [InlineData("unknown-source",false)]
    [InlineData("wrong-pin",false)]
    [InlineData("duplicate-source",false)]
    [InlineData("duplicate-key",false)]
    [InlineData("outside-key-window",false)]
    public void Registry_enforces_source_key_and_current_snapshot(string scenario,bool accepted)
    {
        using var rsa=RSA.Create(2048);
        var entry=new ResearchAbstentionTrustedRegistry.Key("source-a",Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()),
            Now.AddDays(-2),Now.AddDays(2),null);
        var snapshot=new ResearchAbstentionTrustedRegistry.Snapshot("RAC_RESEARCH_TRUSTED_REGISTRY_V1",Now.AddHours(-1),Now.AddDays(1),[entry]);
        var source="source-a";
        var evaluated=Now.AddMinutes(-5);
        switch(scenario)
        {
            case "revoked": snapshot=snapshot with {Keys=[entry with {RevokedUtc=Now.AddDays(-1)}]}; break;
            case "expired-key": snapshot=snapshot with {Keys=[entry with {ValidUntilUtc=Now}]}; break;
            case "future-key": snapshot=snapshot with {Keys=[entry with {ValidFromUtc=Now.AddHours(1)}]}; break;
            case "expired-snapshot": snapshot=snapshot with {ExpiresUtc=Now}; break;
            case "future-snapshot": snapshot=snapshot with {IssuedUtc=Now.AddMinutes(1)}; break;
            case "long-snapshot": snapshot=snapshot with {ExpiresUtc=Now.AddDays(8)}; break;
            case "unknown-source": source="unknown"; break;
            case "duplicate-source": snapshot=snapshot with {Keys=[entry,entry]}; break;
            case "duplicate-key": snapshot=snapshot with {Keys=[entry,entry with {SourceId="source-b"}]}; break;
            case "outside-key-window": evaluated=Now.AddDays(-3); break;
        }
        var registry=Serialize(snapshot);
        var report=JsonSerializer.SerializeToUtf8Bytes(ResearchAbstentionAudit.Evaluate(Input,evaluated));
        var signature=rsa.SignData(ResearchAbstentionAuditAttestation.SigningPayload(Input,report),HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        var result=ResearchAbstentionTrustedRegistry.Verify(Input,report,registry,signature,source,
            scenario=="wrong-pin"?new string('0',64):Pin(registry),Now);
        Assert.Equal(accepted,result.RegistryVerified && result.SignatureVerified && result.ReplayConsistent);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Malformed_registry_fails_closed_even_with_matching_pin()
    {
        var registry=Encoding.UTF8.GetBytes("{\"Schema\":\"x\",\"Schema\":\"x\",\"IssuedUtc\":null,\"ExpiresUtc\":null,\"Keys\":[]}");
        var result=ResearchAbstentionTrustedRegistry.Verify(Input,[],registry,[],"source-a",Pin(registry),Now);
        Assert.False(result.RegistryVerified);
        Assert.False(result.TradingAuthorized);
    }
}
