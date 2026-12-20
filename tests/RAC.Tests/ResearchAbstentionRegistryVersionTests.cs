using RAC.Application;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionRegistryVersionTests
{
    private static readonly DateTimeOffset Now=new(2026,12,20,0,0,0,TimeSpan.Zero);
    private static readonly byte[] Input=Encoding.UTF8.GetBytes("{\"BaselineProbability\":0.5,\"Observations\":[]}");
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static byte[] Envelope(long version,string previous,DateTimeOffset issued,RSA key)
    {
        var snapshot=new ResearchAbstentionTrustedRegistry.Snapshot("RAC_RESEARCH_TRUSTED_REGISTRY_V1",issued,Now.AddDays(1),
            [new("source-a",Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),Now.AddDays(-3),Now.AddDays(3),null)]);
        return JsonSerializer.SerializeToUtf8Bytes(new ResearchAbstentionRegistryVersion.Envelope(
            "RAC_RESEARCH_REGISTRY_ENVELOPE_V1",version,previous,Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(snapshot))));
    }

    [Theory]
    [InlineData("next",true)]
    [InlineData("same",true)]
    [InlineData("rollback",false)]
    [InlineData("conflict",false)]
    [InlineData("gap",false)]
    [InlineData("wrong-parent",false)]
    [InlineData("old-timestamp",false)]
    [InlineData("wrong-pin",false)]
    [InlineData("no-checkpoint",false)]
    [InlineData("bad-signature",false)]
    public void Version_and_checkpoint_policy(string scenario,bool accepted)
    {
        using var rsa=RSA.Create(2048);
        var previous=Envelope(2,new string('0',64),Now.AddHours(-2),rsa);
        var checkpoint=new ResearchAbstentionRegistryVersion.Checkpoint(2,Hash(previous),Now.AddHours(-2));
        var candidate=scenario switch
        {
            "same"=>previous,
            "rollback"=>Envelope(1,new string('0',64),Now.AddHours(-3),rsa),
            "conflict"=>Envelope(2,new string('0',64),Now.AddHours(-1),rsa),
            "gap"=>Envelope(4,Hash(previous),Now.AddHours(-1),rsa),
            "wrong-parent"=>Envelope(3,new string('0',64),Now.AddHours(-1),rsa),
            "old-timestamp"=>Envelope(3,Hash(previous),Now.AddHours(-3),rsa),
            _=>Envelope(3,Hash(previous),Now.AddHours(-1),rsa)
        };
        var report=JsonSerializer.SerializeToUtf8Bytes(ResearchAbstentionAudit.Evaluate(Input,Now));
        var signature=rsa.SignData(ResearchAbstentionAuditAttestation.SigningPayload(Input,report),HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        if(scenario=="bad-signature")signature[0]^=1;
        var result=ResearchAbstentionRegistryVersion.Verify(Input,report,candidate,signature,"source-a",
            scenario=="wrong-pin"?new string('0',64):Hash(candidate),scenario=="no-checkpoint"?null:checkpoint,Now);
        Assert.Equal(accepted,result.RegistryVerified && result.SignatureVerified && result.ReplayConsistent);
        Assert.Equal(accepted || scenario=="bad-signature",result.NextCheckpoint is not null);
        Assert.False(result.TradingAuthorized);
        if(accepted)
        {
            Assert.Equal(Hash(candidate),result.NextCheckpoint!.EnvelopeSha256);
            Assert.Equal(scenario=="same"?2L:3L,result.NextCheckpoint.Version);
        }
    }

    [Fact]
    public void Duplicate_envelope_field_is_rejected()
    {
        var bytes=Encoding.UTF8.GetBytes("{\"Schema\":\"x\",\"Schema\":\"x\",\"Version\":2,\"RegistryBase64\":\"\"}");
        var result=ResearchAbstentionRegistryVersion.Verify(Input,[],bytes,[],"source-a",Hash(bytes),new(1,new string('0',64),Now),Now);
        Assert.False(result.VersionVerified);
        Assert.Null(result.NextCheckpoint);
    }
}
