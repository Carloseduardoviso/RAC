using RAC.Application;
using RAC.Infrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionCheckpointStoreTests : IDisposable
{
    private readonly string directory=Path.Combine(Path.GetTempPath(),"rac-checkpoint-"+Guid.NewGuid().ToString("N"));
    private readonly byte[] key=RandomNumberGenerator.GetBytes(32);
    private static readonly DateTimeOffset Now=new(2026,12,20,0,0,0,TimeSpan.Zero);
    private static readonly byte[] Input=Encoding.UTF8.GetBytes("{\"BaselineProbability\":0.5,\"Observations\":[]}");
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static ResearchAbstentionRegistryVersion.Checkpoint Anchor=>new(1,new string('A',64),Now.AddHours(-2));

    public ResearchAbstentionCheckpointStoreTests()=>Directory.CreateDirectory(directory);
    public void Dispose()=>Directory.Delete(directory,true);

    [Fact]
    public void Bootstrap_is_explicit_and_cannot_reset_existing_state()
    {
        Assert.Throws<FileNotFoundException>(()=>ResearchAbstentionCheckpointStore.Read(directory,key,Anchor,Now));
        ResearchAbstentionCheckpointStore.Initialize(directory,key,Anchor,Now);
        Assert.Equal(Anchor,ResearchAbstentionCheckpointStore.Read(directory,key,Anchor,Now));
        Assert.Throws<IOException>(()=>ResearchAbstentionCheckpointStore.Initialize(directory,key,Anchor,Now));
        Assert.Equal(Anchor,ResearchAbstentionCheckpointStore.Read(directory,key,Anchor,Now));
    }

    [Fact]
    public void Modified_file_or_wrong_key_fails_closed()
    {
        ResearchAbstentionCheckpointStore.Initialize(directory,key,Anchor,Now);
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCheckpointStore.Read(directory,RandomNumberGenerator.GetBytes(32),Anchor,Now));
        var path=Path.Combine(directory,"checkpoint.bin");
        var bytes=File.ReadAllBytes(path);bytes[8]^=1;File.WriteAllBytes(path,bytes);
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCheckpointStore.Read(directory,key,Anchor,Now));
    }

    [Fact]
    public void External_floor_rejects_older_authentic_file()
    {
        ResearchAbstentionCheckpointStore.Initialize(directory,key,Anchor,Now);
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCheckpointStore.Read(directory,key,new(2,new string('B',64),Now.AddHours(-1)),Now));
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCheckpointStore.Read(directory,key,Anchor with {EnvelopeSha256=new string('B',64)},Now));
    }

    [Fact]
    public void Exclusive_lock_prevents_concurrent_access()
    {
        ResearchAbstentionCheckpointStore.Initialize(directory,key,Anchor,Now);
        using var guard=new FileStream(Path.Combine(directory,"checkpoint.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        Assert.Throws<IOException>(()=>ResearchAbstentionCheckpointStore.Read(directory,key,Anchor,Now));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Verified_new_registry_advances_even_when_evidence_signature_is_rejected(bool corrupt)
    {
        ResearchAbstentionCheckpointStore.Initialize(directory,key,Anchor,Now);
        var before=File.ReadAllBytes(Path.Combine(directory,"checkpoint.bin"));
        using var rsa=RSA.Create(2048);
        var snapshot=new ResearchAbstentionTrustedRegistry.Snapshot("RAC_RESEARCH_TRUSTED_REGISTRY_V1",Now.AddHours(-1),Now.AddDays(1),
            [new("source-a",Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()),Now.AddDays(-3),Now.AddDays(3),null)]);
        var envelope=JsonSerializer.SerializeToUtf8Bytes(new ResearchAbstentionRegistryVersion.Envelope(
            "RAC_RESEARCH_REGISTRY_ENVELOPE_V1",2,Anchor.EnvelopeSha256,Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(snapshot))));
        var report=JsonSerializer.SerializeToUtf8Bytes(ResearchAbstentionAudit.Evaluate(Input,Now));
        var signature=rsa.SignData(ResearchAbstentionAuditAttestation.SigningPayload(Input,report),HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        if(corrupt)signature[0]^=1;
        var outcome=ResearchAbstentionCheckpointStore.VerifyAndAdvance(directory,key,Anchor,Input,report,envelope,signature,"source-a",Hash(envelope),Now);
        Assert.Equal(!corrupt,outcome.Verification.SignatureVerified);
        Assert.Equal(2L,outcome.PersistedCheckpoint.Version);
        Assert.False(outcome.TradingAuthorized);
        Assert.Equal(outcome.PersistedCheckpoint,ResearchAbstentionCheckpointStore.Read(directory,key,Anchor,Now));
        // A later trusted floor detects restoration of a previously valid file.
        File.WriteAllBytes(Path.Combine(directory,"checkpoint.bin"),before);
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCheckpointStore.Read(directory,key,outcome.PersistedCheckpoint,Now));
    }

    [Fact]
    public void Unverified_candidate_never_advances_state()
    {
        ResearchAbstentionCheckpointStore.Initialize(directory,key,Anchor,Now);
        var result=ResearchAbstentionCheckpointStore.VerifyAndAdvance(directory,key,Anchor,Input,[],[1],[],"source-a",new string('0',64),Now);
        Assert.False(result.Verification.VersionVerified);
        Assert.Equal(Anchor,result.PersistedCheckpoint);
        Assert.Equal(Anchor,ResearchAbstentionCheckpointStore.Read(directory,key,Anchor,Now));
    }
}
