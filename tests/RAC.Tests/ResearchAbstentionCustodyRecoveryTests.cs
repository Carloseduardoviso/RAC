using RAC.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Security.Claims;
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

    [Fact]
    public void Restored_custody_backup_requires_external_floor_and_preserves_head()
    {
        var backup=Path.Combine(dir,"backup");
        Directory.CreateDirectory(backup);
        foreach(var file in Directory.GetFiles(dir))
            File.Copy(file,Path.Combine(backup,Path.GetFileName(file)));
        Interrupt("AFTER_JOURNAL");
        var receipt=Assert.IsType<ResearchAbstentionCustodyJournal.Receipt>(Recover());
        var floor=ResearchAbstentionCheckpointStore.Read(dir,checkpointKey,Anchor,Now);
        var restored=Path.Combine(dir,"restored");
        Directory.CreateDirectory(restored);
        foreach(var file in Directory.GetFiles(dir))
            File.Copy(file,Path.Combine(restored,Path.GetFileName(file)));
        Assert.Equal(receipt.Head,ResearchAbstentionCustodyJournal.ReadHead(restored,journalKey,receipt.Head));
        Assert.Equal(floor,ResearchAbstentionCheckpointStore.Read(restored,checkpointKey,floor,Now));
        Assert.Throws<InvalidDataException>(()=>ResearchAbstentionCheckpointStore.Read(backup,checkpointKey,floor,Now));
        Assert.False(receipt.TradingAuthorized);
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

    [Fact]
    public void Recovery_rejects_lost_intent_after_checkpoint_without_mutating_evidence()
    {
        Interrupt("AFTER_CHECKPOINT");
        File.Delete(Path.Combine(dir,"custody.pending"));
        var checkpoint=File.ReadAllBytes(Path.Combine(dir,"checkpoint.bin"));
        Assert.Throws<InvalidDataException>(()=>Recover());
        Assert.Equal(checkpoint,File.ReadAllBytes(Path.Combine(dir,"checkpoint.bin")));
        Assert.False(File.Exists(Path.Combine(dir,"custody.pending")));
    }

    private IConfiguration CustodyConfiguration(bool enabled=true)
    {
        var args=CliArgs("--forecast-custody-recover");
        return new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["ResearchCustody:StatusEnabled"]=enabled.ToString(),
            ["ResearchCustody:JournalDirectory"]=dir,
            ["ResearchCustody:CheckpointDirectory"]=dir,
            ["ResearchCustody:JournalKeyFile"]=args[2],
            ["ResearchCustody:CheckpointKeyFile"]=args[4],
            ["ResearchCustody:HeadCount"]="0",
            ["ResearchCustody:HeadSha256"]=args[6],
            ["ResearchCustody:CheckpointVersion"]="1",
            ["ResearchCustody:CheckpointSha256"]=args[8],
            ["ResearchCustody:CheckpointIssuedUtc"]=args[9]
        }).Build();
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>Now.AddSeconds(2);
    }

    [Fact]
    public void Status_reads_consistent_state_without_changing_evidence()
    {
        Interrupt("AFTER_CHECKPOINT");
        Assert.NotNull(Recover());
        var config=CustodyConfiguration();
        var journal=File.ReadAllBytes(Path.Combine(dir,"custody.jsonl"));
        var checkpoint=File.ReadAllBytes(Path.Combine(dir,"checkpoint.bin"));
        var result=new RacResearchCustodyStatus(config,new FixedClock()).Read();
        Assert.Equal("CONSISTENT",result.State);
        Assert.Equal(1,result.JournalCount);
        Assert.Equal(2,result.CheckpointVersion);
        Assert.False(result.TradingAuthorized);
        Assert.Equal(journal,File.ReadAllBytes(Path.Combine(dir,"custody.jsonl")));
        Assert.Equal(checkpoint,File.ReadAllBytes(Path.Combine(dir,"checkpoint.bin")));
    }

    [Theory]
    [InlineData("AFTER_INTENT",false)]
    [InlineData("AFTER_CHECKPOINT",false)]
    [InlineData("AFTER_JOURNAL",false)]
    [InlineData("AFTER_CHECKPOINT",true)]
    public void Status_blocks_pending_or_mismatched_state(string stage,bool removeIntent)
    {
        Interrupt(stage);
        var pending=Path.Combine(dir,"custody.pending");
        if(removeIntent)File.Delete(pending); // simulate lost intent in isolated test
        var result=new RacResearchCustodyStatus(CustodyConfiguration(),new FixedClock()).Read();
        Assert.Equal("UNAVAILABLE",result.State);
        Assert.Null(result.JournalCount);
        Assert.False(result.TradingAuthorized);
        Assert.Equal(!removeIntent,File.Exists(pending));
    }

    [Fact]
    public void Status_hides_state_if_disabled_or_wrong_key()
    {
        var config=CustodyConfiguration(false);
        Assert.Equal("DISABLED",new RacResearchCustodyStatus(config,new FixedClock()).Read().State);
        var services=new ServiceCollection();
        services.AddRacResearchCustodyStatus(config);
        Assert.DoesNotContain(services,d=>d.ServiceType==typeof(RacResearchCustodyStatus));
        config["ResearchCustody:StatusEnabled"]="true";
        File.WriteAllBytes(config["ResearchCustody:JournalKeyFile"]!,RandomNumberGenerator.GetBytes(32));
        // An empty journal cannot authenticate a journal key; use a non-empty journal.
        Interrupt("AFTER_JOURNAL");
        Assert.NotNull(Recover());
        var status=new RacResearchCustodyStatus(config,new FixedClock()).Read();
        Assert.Equal("UNAVAILABLE",status.State);
        Assert.Null(status.JournalHeadSha256);
    }

    [Fact]
    public async Task Status_http_requires_reviewer_and_is_get_only()
    {
        Interrupt("AFTER_CHECKPOINT");
        Assert.NotNull(Recover());
        var builder=WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var config=CustodyConfiguration();
        builder.Services.AddSingleton(new RacResearchCustodyStatus(config,new FixedClock()));
        var monitor=new RacResearchCustodyMonitor(new RacResearchCustodyStatus(config,new FixedClock()).Read,
            ()=>config["ResearchCustody:StatusEnabled"]=="True",new FixedClock(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<RacResearchCustodyMonitor>.Instance,TimeSpan.FromSeconds(60));
        monitor.Poll();
        builder.Services.AddSingleton(monitor);
        var history=new RacResearchCustodyHistory(dir);
        history.Record("UNAVAILABLE",Now);
        history.Record("CONSISTENT",Now.AddSeconds(1));
        builder.Services.AddSingleton(history);
        builder.Services.AddAuthentication("test").AddCookie("test",o=>{
            o.Events.OnRedirectToLogin=c=>{c.Response.StatusCode=401;return Task.CompletedTask;};
            o.Events.OnRedirectToAccessDenied=c=>{c.Response.StatusCode=403;return Task.CompletedTask;};
        });
        builder.Services.AddAuthorization(o=>o.AddPolicy("RacRiskReviewer",p=>p.RequireRole("RiskReviewer")));
        await using var app=builder.Build();
        app.UseAuthentication();app.UseAuthorization();
        app.MapRacResearchCustodyStatus();
        app.MapRacResearchCustodyMonitor();
        app.MapRacResearchCustodyHistory();
        await app.StartAsync();
        try
        {
            using var client=new HttpClient{BaseAddress=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())};
            const string url="/api/ana/research/custody-status";
            const string monitorUrl="/api/ana/research/custody-monitor";
            const string historyUrl="/api/ana/research/custody-history";
            Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(historyUrl)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(monitorUrl)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,(await client.GetAsync(url)).StatusCode);
            var options=app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>().Get("test");
            string Cookie(string role)
            {
                var identity=new ClaimsIdentity([new Claim(ClaimTypes.Role,role)],"test");
                var ticket=new Microsoft.AspNetCore.Authentication.AuthenticationTicket(new ClaimsPrincipal(identity),"test");
                return options.Cookie.Name+"="+options.TicketDataFormat.Protect(ticket);
            }
            client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie",Cookie("Viewer"));
            Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(monitorUrl)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(historyUrl)).StatusCode);
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie",Cookie("RiskReviewer"));
            using var response=await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("CONSISTENT",doc.RootElement.GetProperty("state").GetString());
            Assert.False(doc.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            Assert.Equal(HttpStatusCode.MethodNotAllowed,(await client.PostAsync(url,null)).StatusCode);
            using var monitorResponse=await client.GetAsync(monitorUrl);
            Assert.Equal(HttpStatusCode.OK,monitorResponse.StatusCode);
            Assert.True(monitorResponse.Headers.CacheControl?.NoStore);
            using var monitorJson=JsonDocument.Parse(await monitorResponse.Content.ReadAsStringAsync());
            Assert.False(monitorJson.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            Assert.Equal(HttpStatusCode.MethodNotAllowed,(await client.PostAsync(monitorUrl,null)).StatusCode);
            using var historyResponse=await client.GetAsync(historyUrl+"?limit=1");
            Assert.Equal(HttpStatusCode.OK,historyResponse.StatusCode);
            Assert.True(historyResponse.Headers.CacheControl?.NoStore);
            using var historyJson=JsonDocument.Parse(await historyResponse.Content.ReadAsStringAsync());
            Assert.False(historyJson.RootElement.GetProperty("tradingAuthorized").GetBoolean());
            Assert.Single(historyJson.RootElement.GetProperty("events").EnumerateArray());
            Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync(historyUrl+"?limit=101")).StatusCode);
            Assert.Equal(HttpStatusCode.MethodNotAllowed,(await client.PostAsync(historyUrl,null)).StatusCode);
            config["ResearchCustody:StatusEnabled"]="false";
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await client.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await client.GetAsync(monitorUrl)).StatusCode);
        }
        finally {await app.StopAsync();}
    }

    [Fact]
    public void Empty_journal_is_not_reported_as_authenticated()
    {
        var config=CustodyConfiguration();
        var result=new RacResearchCustodyStatus(config,new FixedClock()).Read();
        Assert.Equal("EMPTY_UNVERIFIED",result.State);
        Assert.Null(result.JournalCount);
        Assert.False(result.TradingAuthorized);
    }

    [Fact]
    public void Monitor_detects_real_pending_intent_then_manual_recovery()
    {
        Interrupt("AFTER_CHECKPOINT");
        var config=CustodyConfiguration();
        var status=new RacResearchCustodyStatus(config,new FixedClock());
        var monitor=new RacResearchCustodyMonitor(status.Read,()=>true,new FixedClock(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<RacResearchCustodyMonitor>.Instance,TimeSpan.FromSeconds(60));
        monitor.Poll();
        Assert.Equal("UNAVAILABLE",monitor.ReadSnapshot().State);
        Assert.True(File.Exists(Path.Combine(dir,"custody.pending")));
        Assert.NotNull(Recover());
        monitor.Poll();
        Assert.Equal("CONSISTENT",monitor.ReadSnapshot().State);
        Assert.False(monitor.ReadSnapshot().TradingAuthorized);
    }
}
