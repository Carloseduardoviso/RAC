using RAC.Application;
using RAC.Infrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;
public sealed class ResearchAbstentionCustodyRecoveryTests : IDisposable
{
    private readonly string dir=Path.Combine(Path.GetTempPath(),"rac-recovery-"+Guid.NewGuid().ToString("N"));
    private readonly byte[] journalKey=RandomNumberGenerator.GetBytes(32), checkpointKey=RandomNumberGenerator.GetBytes(32);
    private static readonly DateTimeOffset Now=new(2026,12,20,0,0,0,TimeSpan.Zero);
    private static readonly ResearchAbstentionRegistryVersion.Checkpoint Anchor=new(1,new string('A',64),Now.AddHours(-2));
    public ResearchAbstentionCustodyRecoveryTests()
    {
        Directory.CreateDirectory(dir);
        ResearchAbstentionCustodyJournal.Initialize(dir,journalKey);
        ResearchAbstentionCheckpointStore.Initialize(dir,checkpointKey,Anchor,Now);
    }
    public void Dispose()=>Directory.Delete(dir,true);
    private void Interrupt(string stage,bool blocked=false)
    {
        byte[] input=Encoding.UTF8.GetBytes("{\"BaselineProbability\":0.5,\"Observations\":[]}");
        using var rsa=RSA.Create(2048);
        var snapshot=new ResearchAbstentionTrustedRegistry.Snapshot("RAC_RESEARCH_TRUSTED_REGISTRY_V1",Now.AddHours(-1),Now.AddDays(1),
            [new("source-a",Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()),Now.AddDays(-3),Now.AddDays(3),null)]);
        var envelope=JsonSerializer.SerializeToUtf8Bytes(new ResearchAbstentionRegistryVersion.Envelope(
            "RAC_RESEARCH_REGISTRY_ENVELOPE_V1",2,Anchor.EnvelopeSha256,Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(snapshot))));
        var report=JsonSerializer.SerializeToUtf8Bytes(ResearchAbstentionAudit.Evaluate(input,Now));
        var signature=rsa.SignData(ResearchAbstentionAuditAttestation.SigningPayload(input,report),HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        Action operation=()=>ResearchAbstentionCustodyJournal.VerifyAndRecordCore(dir,journalKey,ResearchAbstentionCustodyJournal.Genesis,
            dir,checkpointKey,Anchor,input,report,envelope,signature,"source-a",Convert.ToHexString(SHA256.HashData(envelope)),Now,
            point=>{if(point==stage)throw new IOException("Simulated interruption");});
        if(blocked) Assert.Throws<InvalidDataException>(operation);
        else Assert.Throws<IOException>(operation);
    }
    private ResearchAbstentionCustodyJournal.Receipt? Recover()=>ResearchAbstentionCustodyJournal.RecoverPending(dir,journalKey,
        ResearchAbstentionCustodyJournal.Genesis,dir,checkpointKey,Anchor,Now.AddSeconds(1));

    [Theory]
    [InlineData("AFTER_INTENT",1L,false)]
    [InlineData("AFTER_CHECKPOINT",2L,true)]
    [InlineData("AFTER_JOURNAL",2L,true)]
    public void Recovery_is_idempotent_after_interruption(string stage,long version,bool verified)
    {
        Interrupt(stage);
        Interrupt(stage,true);
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCustodyJournal.ReadHead(dir,journalKey,ResearchAbstentionCustodyJournal.Genesis));
        var receipt=Assert.IsType<ResearchAbstentionCustodyJournal.Receipt>(Recover());
        Assert.Equal(1,receipt.Head.Count);
        Assert.Equal(version,receipt.Entry.CheckpointVersion);
        Assert.Equal(verified,receipt.Entry.SignatureVerified);
        Assert.False(receipt.TradingAuthorized);
        if(!verified)Assert.Equal("CUSTODY_ABORTED_BEFORE_CHECKPOINT",receipt.Entry.Reason);
        Assert.Null(Recover());
        Assert.Equal(receipt.Head,ResearchAbstentionCustodyJournal.ReadHead(dir,journalKey,receipt.Head));
        Assert.Equal(version,ResearchAbstentionCheckpointStore.Read(dir,checkpointKey,Anchor,Now).Version);
    }

    [Fact]
    public void Tampered_intent_cannot_be_replayed()
    {
        Interrupt("AFTER_CHECKPOINT");
        var path=Path.Combine(dir,"custody.pending");
        var data=File.ReadAllText(path);
        var index=data.IndexOf("MacHex",StringComparison.Ordinal)+9;
        var chars=data.ToCharArray();chars[index]=chars[index]=='A'?'B':'A';File.WriteAllText(path,new string(chars));
        Assert.Throws<InvalidDataException>(()=>Recover());
        Assert.True(File.Exists(path));
    }
}
