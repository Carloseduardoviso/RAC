using RAC.Application;
using RAC.Infrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodyJournalTests : IDisposable
{
    private readonly string directory=Path.Combine(Path.GetTempPath(),"rac-custody-"+Guid.NewGuid().ToString("N"));
    private readonly byte[] journalKey=RandomNumberGenerator.GetBytes(32);
    private readonly byte[] checkpointKey=RandomNumberGenerator.GetBytes(32);
    private static readonly DateTimeOffset Now=new(2026,12,20,0,0,0,TimeSpan.Zero);
    private static readonly byte[] Input=Encoding.UTF8.GetBytes("{\"BaselineProbability\":0.5,\"Observations\":[]}");
    private static ResearchAbstentionRegistryVersion.Checkpoint Anchor=>new(1,new string('A',64),Now.AddHours(-2));
    private string Journal=>Path.Combine(directory,"custody.jsonl");
    public ResearchAbstentionCustodyJournalTests()
    {
        Directory.CreateDirectory(directory);
        ResearchAbstentionCheckpointStore.Initialize(directory,checkpointKey,Anchor,Now);
        ResearchAbstentionCustodyJournal.Initialize(directory,journalKey);
    }
    public void Dispose()=>Directory.Delete(directory,true);
    private ResearchAbstentionCustodyJournal.Receipt Reject(ResearchAbstentionCustodyJournal.Head head,DateTimeOffset now)=>
        ResearchAbstentionCustodyJournal.VerifyAndRecord(directory,journalKey,head,directory,checkpointKey,Anchor,Input,[],[1],[],"source-a",new string('0',64),now);

    [Fact]
    public void Rejected_evidence_is_recorded_and_linked()
    {
        var first=Reject(ResearchAbstentionCustodyJournal.Genesis,Now);
        var second=Reject(first.Head,Now.AddSeconds(1));
        Assert.Equal(2,second.Head.Count);
        Assert.Equal(first.Head.Sha256,second.Entry.PreviousSha256);
        Assert.False(second.Entry.SignatureVerified);
        Assert.False(second.TradingAuthorized);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Input)),second.Entry.InputSha256);
        Assert.Equal(second.Head,ResearchAbstentionCustodyJournal.ReadHead(directory,journalKey,first.Head));
    }

    [Fact]
    public void Valid_signature_records_validated_checkpoint_without_trading_authority()
    {
        using var rsa=RSA.Create(2048);
        var snapshot=new ResearchAbstentionTrustedRegistry.Snapshot("RAC_RESEARCH_TRUSTED_REGISTRY_V1",Now.AddHours(-1),Now.AddDays(1),
            [new("source-a",Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()),Now.AddDays(-3),Now.AddDays(3),null)]);
        var envelope=JsonSerializer.SerializeToUtf8Bytes(new ResearchAbstentionRegistryVersion.Envelope(
            "RAC_RESEARCH_REGISTRY_ENVELOPE_V1",2,Anchor.EnvelopeSha256,Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(snapshot))));
        var report=JsonSerializer.SerializeToUtf8Bytes(ResearchAbstentionAudit.Evaluate(Input,Now));
        var signature=rsa.SignData(ResearchAbstentionAuditAttestation.SigningPayload(Input,report),HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        var receipt=ResearchAbstentionCustodyJournal.VerifyAndRecord(directory,journalKey,ResearchAbstentionCustodyJournal.Genesis,
            directory,checkpointKey,Anchor,Input,report,envelope,signature,"source-a",Convert.ToHexString(SHA256.HashData(envelope)),Now);
        Assert.True(receipt.Entry.ReplayConsistent);
        Assert.True(receipt.Entry.SignatureVerified);
        Assert.Equal(2L,receipt.Entry.CheckpointVersion);
        Assert.False(receipt.Entry.TradingAuthorized);
        Assert.Equal(receipt.Head,ResearchAbstentionCustodyJournal.ReadHead(directory,journalKey,receipt.Head));
    }

    [Fact]
    public void Truncation_detected_by_external_head()
    {
        var first=Reject(ResearchAbstentionCustodyJournal.Genesis,Now);
        var prior=File.ReadAllBytes(Journal);
        var second=Reject(first.Head,Now);
        File.WriteAllBytes(Journal,prior);
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCustodyJournal.ReadHead(directory,journalKey,second.Head));
    }

    [Fact]
    public void Altered_frame_and_wrong_key_rejected()
    {
        var receipt=Reject(ResearchAbstentionCustodyJournal.Genesis,Now);
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCustodyJournal.ReadHead(directory,RandomNumberGenerator.GetBytes(32),receipt.Head));
        var data=File.ReadAllText(Journal);
        var index=data.IndexOf("MacHex",StringComparison.Ordinal)+9;
        var chars=data.ToCharArray();chars[index]=chars[index]=='A'?'B':'A';File.WriteAllText(Journal,new string(chars));
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCustodyJournal.ReadHead(directory,journalKey,receipt.Head));
    }

    [Fact]
    public void Cannot_reset_journal_or_write_with_reused_key()
    {
        Assert.Throws<IOException>(()=>ResearchAbstentionCustodyJournal.Initialize(directory,journalKey));
        Assert.Throws<ArgumentException>(()=>ResearchAbstentionCustodyJournal.VerifyAndRecord(directory,journalKey,
            ResearchAbstentionCustodyJournal.Genesis,directory,journalKey,Anchor,Input,[],[1],[],"source-a",new string('0',64),Now));
    }

    [Fact]
    public void Clock_rollback_is_rejected()
    {
        var first=Reject(ResearchAbstentionCustodyJournal.Genesis,Now);
        Assert.Throws<InvalidDataException>(()=>Reject(first.Head,Now.AddSeconds(-1)));
        Assert.Equal(first.Head,ResearchAbstentionCustodyJournal.ReadHead(directory,journalKey,first.Head));
    }
}
