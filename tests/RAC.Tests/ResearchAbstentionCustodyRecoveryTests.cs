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

    private string[] CliArgs(string command)
    {
        var j=Path.Combine(dir,"journal.key");
        var c=Path.Combine(dir,"checkpoint.key");
        File.WriteAllBytes(j,journalKey);File.WriteAllBytes(c,checkpointKey);
        return [command,dir,j,dir,c,"0",ResearchAbstentionCustodyJournal.Genesis.Sha256,
            "1",Anchor.EnvelopeSha256,Anchor.IssuedUtc.ToString("O")];
    }

    [Theory]
    [InlineData("AFTER_INTENT")]
    [InlineData("AFTER_CHECKPOINT")]
    [InlineData("AFTER_JOURNAL")]
    public void Offline_cli_recovers_and_does_not_duplicate(string stage)
    {
        Interrupt(stage);
        var args=CliArgs("--forecast-custody-recover");
        using var output=new StringWriter();
        using var error=new StringWriter();
        Assert.Equal(0,ResearchAbstentionCustodyCli.Run(args,output,error,Now.AddSeconds(1)));
        using var doc=JsonDocument.Parse(output.ToString());
        Assert.Equal("RECOVERED",doc.RootElement.GetProperty("Status").GetString());
        Assert.False(doc.RootElement.GetProperty("TradingAuthorized").GetBoolean());
        output.GetStringBuilder().Clear();
        Assert.Equal(0,ResearchAbstentionCustodyCli.Run(args,output,error,Now.AddSeconds(2)));
        Assert.Contains("NO_PENDING_INTENT",output.ToString());
        Assert.Equal(1,ResearchAbstentionCustodyJournal.ReadHead(dir,journalKey,ResearchAbstentionCustodyJournal.Genesis).Count);
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void Offline_cli_rejects_invalid_key_without_disclosing_it()
    {
        Interrupt("AFTER_CHECKPOINT");
        var args=CliArgs("--forecast-custody-recover");
        File.WriteAllBytes(args[2],RandomNumberGenerator.GetBytes(32));
        using var output=new StringWriter();using var error=new StringWriter();
        Assert.Equal(3,ResearchAbstentionCustodyCli.Run(args,output,error,Now.AddSeconds(1)));
        Assert.Empty(output.ToString());
        Assert.StartsWith("CUSTODY_FAILED:",error.ToString());
        Assert.True(File.Exists(Path.Combine(dir,"custody.pending")));
    }

    [Fact]
    public void Offline_cli_records_rejected_evidence_and_reports_denial()
    {
        var args=CliArgs("--forecast-custody-record");
        var evidence=new[]{"input.json","report.json","envelope.json","signature.bin"}.Select(x=>Path.Combine(dir,x)).ToArray();
        foreach(var path in evidence) File.WriteAllText(path,"{}");
        args=[..args,..evidence,"source-a",new string('A',64)];
        using var output=new StringWriter();using var error=new StringWriter();
        Assert.Equal(3,ResearchAbstentionCustodyCli.Run(args,output,error,Now.AddSeconds(1)));
        using var doc=JsonDocument.Parse(output.ToString());
        Assert.Equal("RECORDED",doc.RootElement.GetProperty("Status").GetString());
        Assert.False(doc.RootElement.GetProperty("TradingAuthorized").GetBoolean());
        Assert.Equal(1,ResearchAbstentionCustodyJournal.ReadHead(dir,journalKey,ResearchAbstentionCustodyJournal.Genesis).Count);
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void Offline_cli_requires_explicit_arguments()
    {
        using var output=new StringWriter();using var error=new StringWriter();
        Assert.Equal(2,ResearchAbstentionCustodyCli.Run(["--forecast-custody-record"],output,error,Now));
        Assert.Empty(output.ToString());
        Assert.Contains("Usage:",error.ToString());
    }

    [Fact]
    public void Offline_cli_records_valid_signed_evidence_but_cannot_authorize_trading()
    {
        var args=CliArgs("--forecast-custody-record");
        byte[] input=Encoding.UTF8.GetBytes("{\"BaselineProbability\":0.5,\"Observations\":[]}");
        using var rsa=RSA.Create(2048);
        var snapshot=new ResearchAbstentionTrustedRegistry.Snapshot("RAC_RESEARCH_TRUSTED_REGISTRY_V1",Now.AddHours(-1),Now.AddDays(1),
            [new("source-a",Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()),Now.AddDays(-3),Now.AddDays(3),null)]);
        var envelope=JsonSerializer.SerializeToUtf8Bytes(new ResearchAbstentionRegistryVersion.Envelope(
            "RAC_RESEARCH_REGISTRY_ENVELOPE_V1",2,Anchor.EnvelopeSha256,Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(snapshot))));
        var report=JsonSerializer.SerializeToUtf8Bytes(ResearchAbstentionAudit.Evaluate(input,Now));
        var signature=rsa.SignData(ResearchAbstentionAuditAttestation.SigningPayload(input,report),HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        var evidence=new[]{"input.json","report.json","envelope.json","signature.bin"}.Select(x=>Path.Combine(dir,x)).ToArray();
        byte[][] contents=[input,report,envelope,signature];
        for(int i=0;i<evidence.Length;i++)File.WriteAllBytes(evidence[i],contents[i]);
        args=[..args,..evidence,"source-a",Convert.ToHexString(SHA256.HashData(envelope))];
        using var output=new StringWriter();using var error=new StringWriter();
        Assert.Equal(0,ResearchAbstentionCustodyCli.Run(args,output,error,Now));
        using var doc=JsonDocument.Parse(output.ToString());
        Assert.False(doc.RootElement.GetProperty("TradingAuthorized").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("Receipt").GetProperty("Entry").GetProperty("SignatureVerified").GetBoolean());
        Assert.Equal(2,ResearchAbstentionCheckpointStore.Read(dir,checkpointKey,Anchor,Now).Version);
        Assert.Empty(error.ToString());
    }

    [Fact]
    public void No_pending_intent_does_not_hide_bad_checkpoint_key()
    {
        var args=CliArgs("--forecast-custody-recover");
        File.WriteAllBytes(args[4],RandomNumberGenerator.GetBytes(32));
        using var output=new StringWriter();using var error=new StringWriter();
        Assert.Equal(3,ResearchAbstentionCustodyCli.Run(args,output,error,Now));
        Assert.Empty(output.ToString());
    }
}
