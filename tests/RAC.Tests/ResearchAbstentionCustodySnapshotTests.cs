using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Infrastructure;
using RAC.Domain;
using System.Security.Cryptography;
using Attestation=RAC.Application.ResearchCustodySnapshotAttestation;

namespace RAC.Tests;

public sealed class ResearchAbstentionCustodySnapshotTests
{
    private static readonly DateTimeOffset Now=new(2026,12,21,12,0,0,TimeSpan.Zero);
    private sealed class Factory(DbContextOptions<RacDbContext> options):IDbContextFactory<RacDbContext>
    {public RacDbContext CreateDbContext()=>new(options);}
    private static byte[] Sign(RSA rsa,Attestation.Snapshot snapshot)=>rsa.SignData(Attestation.SigningPayload(snapshot),HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
    private static string Pin(byte[] key)=>Convert.ToHexString(SHA256.HashData(key));

    [Fact]
    public void Detached_signature_requires_independently_pinned_key_scope_freshness_and_current_evidence()
    {
        var stream=Guid.NewGuid();
        var signed=new Attestation.Snapshot(stream,Now,"MATCHED",new string('A',64),4,4,1,2,0,1);
        var current=signed with {CapturedUtc=Now.AddMinutes(1)};
        using var rsa=RSA.Create(2048);
        using var other=RSA.Create(2048);
        var key=rsa.ExportSubjectPublicKeyInfo();
        var signature=Sign(rsa,signed);
        Attestation.Result Check(Attestation.Snapshot s,Attestation.Snapshot c,byte[] k,byte[] sig,Guid scope,DateTimeOffset time)=>
            Attestation.Verify(s,c,scope,k,sig,Pin(key),Attestation.CheckpointSha256(signed),time,TimeSpan.FromHours(1));
        var good=Check(signed,current,key,signature,stream,Now.AddMinutes(1));
        Assert.True(good.SignatureVerified);
        Assert.True(good.SnapshotMatched);
        Assert.False(good.IndependentAcceptance);
        Assert.False(good.TradingAuthorized);
        Assert.False(Check(signed,current,other.ExportSubjectPublicKeyInfo(),Sign(other,signed),stream,Now.AddMinutes(1)).SignatureVerified);
        Assert.False(Check(signed,current,key,signature,Guid.NewGuid(),Now.AddMinutes(1)).SnapshotMatched);
        Assert.False(Check(signed,current,key,signature,stream,Now.AddHours(2)).SnapshotMatched);
        Assert.False(Check(signed,current,key,signature,stream,Now).SnapshotMatched);
        var older=signed with {CapturedUtc=Now.AddMinutes(-5)};
        Assert.Equal("TRUSTED_CHECKPOINT_PIN_MISMATCH",Check(older,current,key,Sign(rsa,older),stream,Now.AddMinutes(1)).Reason);
        var changed=current with {RowsSha256=new string('B',64)};
        Assert.True(Check(signed,changed,key,signature,stream,Now.AddMinutes(1)).SignatureVerified);
        Assert.False(Check(signed,changed,key,signature,stream,Now.AddMinutes(1)).SnapshotMatched);
        var incomplete=current with {Integrity="INCOMPLETE"};
        Assert.False(Check(signed,incomplete,key,signature,stream,Now.AddMinutes(1)).SnapshotMatched);
        Assert.False(Check(signed with {RowsSha256=new string('B',64)},changed,key,signature,stream,Now.AddMinutes(1)).SignatureVerified);
        var corrupted=(byte[])signature.Clone();corrupted[0]^=1;
        Assert.False(Check(signed,current,key,corrupted,stream,Now.AddMinutes(1)).SignatureVerified);
        var pkcs1=rsa.SignData(Attestation.SigningPayload(signed),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        Assert.False(Check(signed,current,key,pkcs1,stream,Now.AddMinutes(1)).SignatureVerified);
    }

    [Fact]
    public async Task Snapshot_detects_coherent_tail_deletion_or_orphan_and_has_no_write_side_effects()
    {
        if(!OperatingSystem.IsWindows())return;
        var options=new DbContextOptionsBuilder<RacDbContext>().UseSqlServer(
            @"Server=(localdb)\MSSQLLocalDB;Database=RAC_CUSTODY_SNAPSHOT_TEST_"+Guid.NewGuid().ToString("N")+
            ";Integrated Security=True;Encrypt=True;TrustServerCertificate=True").Options;
        try
        {
            var reviewer=new RacUser{UserName="reviewer",NormalizedUserName="REVIEWER",PasswordHash="test",Role=RacRoles.RiskReviewer};
            await using(var db=new RacDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.Add(reviewer);
                await db.SaveChangesAsync();
            }
            var stream=Guid.NewGuid();
            var factory=new Factory(options);
            var messages=new RacAgentMessageStore(factory);
            var receipts=new RacResearchCustodyReceiptStore(factory);
            var source=new RacResearchCustodyNotice(stream,1,Now.AddHours(-2),"UNAVAILABLE");
            var recovery=new RacResearchCustodyNotice(stream,2,Now.AddHours(-1),"CONSISTENT");
            foreach(var notice in new[]{source,recovery})
                foreach(var recipient in new[]{"ana","carlos"})
                {
                    var message=notice.BuildMessage(recipient);
                    await messages.SaveAsync(message,default);
                    await receipts.ConfirmAsync(message.Id,recipient,Now.AddMinutes(-1),default);
                }
            var inventory=new RacResearchCustodyIncidentInventory(factory,stream,true);
            var incident=Assert.Single((await inventory.ReadAsync(Now,default)).OpenIncidents);
            await new RacResearchCustodyResolutionStore(factory,inventory).ResolveAsync(incident.CorrelationId,incident.ResolutionDigest!,
                "Recovery evidence reviewed.",reviewer.Id,Now,default);
            var reader=new RacResearchCustodySnapshotReader(factory);
            var signed=await reader.CaptureAsync(stream,Now,default);
            Assert.Equal("MATCHED",signed.Integrity);
            Assert.Equal(1,signed.Resolutions);
            Assert.Equal(1,signed.ResolvedIncidents);
            using var rsa=RSA.Create(2048);
            var key=rsa.ExportSubjectPublicKeyInfo();
            var signature=Sign(rsa,signed);
            var next=Now.AddMinutes(1);
            Attestation.Result Verify(Attestation.Snapshot current)=>Attestation.Verify(signed,current,stream,key,signature,Pin(key),Attestation.CheckpointSha256(signed),next,TimeSpan.FromHours(1));
            Assert.True(Verify(await reader.CaptureAsync(stream,next,default)).SnapshotMatched);
            // Coherently remove final transition and its resolution; remaining sequence is structurally valid.
            await using(var db=new RacDbContext(options))
            {
                Assert.Equal(9,await db.AgentMessages.CountAsync());
                var tail=recovery.BuildMessage("ana").CorrelationId;
                db.AgentMessages.RemoveRange(await db.AgentMessages.Where(x=>x.CorrelationId==tail || x.Kind=="CustodyResolution").ToListAsync());
                await db.SaveChangesAsync();
            }
            var changed=await reader.CaptureAsync(stream,next,default);
            Assert.Equal("MATCHED",changed.Integrity);
            Assert.Equal(1,changed.ValidTransitions);
            Assert.False(Verify(changed).SnapshotMatched);
            await using(var db=new RacDbContext(options))
            {
                db.AgentMessages.Add(new RacAgentMessageRecord{Id=Guid.NewGuid(),CorrelationId=Guid.NewGuid(),Sender="research-custody-reader",
                    Recipient="ana",Kind="CustodyReceipt",Content="{}",CreatedUtc=Now});
                await db.SaveChangesAsync();
            }
            Assert.Equal("INCOMPLETE",(await reader.CaptureAsync(stream,next,default)).Integrity);
            await using(var db=new RacDbContext(options))
            {
                Assert.Equal(5,await db.AgentMessages.CountAsync());
                Assert.Empty(await db.AgentTasks.ToListAsync());
                Assert.False(await db.TestnetOrders.AnyAsync());
            }
        }
        finally
        {
            await using var db=new RacDbContext(options);
            await db.Database.EnsureDeletedAsync();
        }
    }
}
