using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RAC.MasterCli;
using Artifact=RAC.MasterCli.MasterManagedArtifactReceipt;

namespace RAC.Tests;

public sealed class MasterManagedArtifactReceiptTests
{
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private static Artifact.Input Input(string path)=>new(path,Hash(File.ReadAllBytes(path)));
    private static (string Revision,Artifact.Input[] Inputs) Actual()
    {
        // Actual compiled project artifacts selected explicitly, never loaded or started.
        var output=new DirectoryInfo(AppContext.BaseDirectory);
        var root=output;
        while(root is not null&&!File.Exists(Path.Combine(root.FullName,"RAC.slnx")))root=root.Parent;
        Assert.NotNull(root);
        var web=Path.Combine(root!.FullName,"src","RAC.Web","bin",output.Parent!.Name,output.Name,"RAC.Web.dll");
        Artifact.Input[] inputs=[Input(Path.Combine(output.FullName,"RAC.Api.dll")),Input(web),
            Input(Path.Combine(output.FullName,"RAC.Infrastructure.dll")),Input(Path.Combine(output.FullName,"RAC.Application.dll"))];
        var version=FileVersionInfo.GetVersionInfo(inputs[0].Path).ProductVersion!;
        var revision=version.Split('+').Last();
        Assert.Matches("^[a-f0-9]{40}$",revision);
        return (revision,inputs);
    }
    private static Artifact.Receipt Inspect(string revision,Artifact.Input[] inputs)=>
        Artifact.Inspect(revision,inputs[0],inputs[1],inputs[2],inputs[3]);

    [Fact]
    public void Actual_compiled_managed_artifacts_observe_revision_bytes_and_exact_inventory_without_execution()
    {
        var (revision,inputs)=Actual();
        var receipt=Inspect(revision,inputs);
        Assert.Equal(2,receipt.SchemaVersion);
        Assert.Equal("MANAGED_ARTIFACT_METADATA_OBSERVED",receipt.Status);
        Assert.Equal(revision,receipt.SourceCommit);
        Assert.Equal(new[]{"RAC.Api","RAC.Web","RAC.Infrastructure","RAC.Application"},receipt.Artifacts.Select(a=>a.AssemblyName));
        Assert.Equal(inputs.Select(x=>x.ExpectedSha256),receipt.Artifacts.Select(a=>a.Sha256));
        Assert.All(receipt.Artifacts,a=>Assert.EndsWith("+"+revision,a.InformationalVersion));
        Assert.Equal(64,receipt.MigrationCount);
        Assert.Equal("8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0",receipt.Schema62Sha256);
        Assert.Equal("E6EB30D2839708C16A1A4D3BD3B65E2B4B2449ECDA9605174A4CD2A15B2D866B",receipt.Schema63Sha256);
        Assert.Equal("CC549D4B81554852273F257E749E0B1C15F503A0C1EC5E96D3E2BD3462BB77DF",receipt.Schema64Sha256);
        Assert.False(receipt.ArtifactProvenanceVerified);
        Assert.False(receipt.ContainerIdentityVerified);
        Assert.False(receipt.RuntimeIntegrationVerified);
        Assert.False(receipt.DatabaseSchemaVerified);
        Assert.False(receipt.ReleaseAccepted);
        Assert.False(receipt.DeploymentAuthorized);
        Assert.False(receipt.ExecutionAuthorized);
        Assert.False(receipt.TradingAuthorized);
        var text=JsonSerializer.Serialize(receipt);
        Assert.All(inputs,i=>Assert.DoesNotContain(i.Path,text));
        Assert.DoesNotContain("linux/amd64",text);
        Assert.DoesNotContain("imageId",text,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(text,JsonSerializer.Serialize(Inspect(revision,inputs)));
    }

    [Fact]
    public void Wrong_revision_digest_missing_or_nonlocal_path_never_yields_partial_receipt()
    {
        var (revision,inputs)=Actual();
        var other=revision[0]=='a'?"b"+revision[1..]:"a"+revision[1..];
        Assert.Throws<InvalidDataException>(()=>Inspect(other,inputs));
        var wrong=inputs.ToArray();wrong[2]=wrong[2] with{ExpectedSha256=new string('A',64)};
        Assert.Throws<InvalidDataException>(()=>Inspect(revision,wrong));
        wrong=inputs.ToArray();wrong[1]=wrong[1] with{Path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"RAC.Web.dll")};
        Assert.Throws<InvalidDataException>(()=>Inspect(revision,wrong));
        wrong=inputs.ToArray();wrong[0]=wrong[0] with{Path="RAC.Api.dll"};
        Assert.Throws<InvalidDataException>(()=>Inspect(revision,wrong));
        Assert.Throws<ArgumentException>(()=>Inspect("invalid",inputs));
    }

    [Fact]
    public void Renamed_or_nonmanaged_bytes_cannot_stand_in_for_the_declared_component()
    {
        var (revision,inputs)=Actual();
        var root=Directory.CreateTempSubdirectory("rac-managed-receipt-test-");
        try
        {
            var path=Path.Combine(root.FullName,"RAC.Web.dll");
            File.Copy(inputs[0].Path,path);
            var wrong=inputs.ToArray();wrong[1]=Input(path);
            Assert.Throws<InvalidDataException>(()=>Inspect(revision,wrong));
            File.WriteAllBytes(path,[1,2,3,4]);
            wrong[1]=Input(path);
            Assert.Throws<InvalidDataException>(()=>Inspect(revision,wrong));
        }
        finally{root.Delete(recursive:true);}
    }

    [Fact]
    public void Altered_migration_attribute_is_rejected_even_if_its_new_file_hash_matches()
    {
        var (revision,inputs)=Actual();
        var root=Directory.CreateTempSubdirectory("rac-managed-receipt-test-");
        try
        {
            var bytes=File.ReadAllBytes(inputs[2].Path);
            var needle=Encoding.UTF8.GetBytes("20270102000000_TaskLifecycleHistory");
            var index=bytes.AsSpan().IndexOf(needle);
            Assert.True(index>=0);
            bytes[index]=(byte)'3';
            var path=Path.Combine(root.FullName,"RAC.Infrastructure.dll");
            File.WriteAllBytes(path,bytes);
            var wrong=inputs.ToArray();wrong[2]=Input(path);
            Assert.Throws<InvalidDataException>(()=>Inspect(revision,wrong));
        }
        finally{root.Delete(recursive:true);}
    }

    [Fact]
    public void Command_requires_every_explicit_component_and_hash_in_fixed_order()
    {
        var (revision,inputs)=Actual();
        string[] args=["recibo-artefatos-gerenciados","--commit",revision,
            "--api",inputs[0].Path,inputs[0].ExpectedSha256,"--web",inputs[1].Path,inputs[1].ExpectedSha256,
            "--infrastructure",inputs[2].Path,inputs[2].ExpectedSha256,"--application",inputs[3].Path,inputs[3].ExpectedSha256];
        Assert.Equal(64,Artifact.Command(args).MigrationCount);
        Assert.Throws<ArgumentException>(()=>Artifact.Command(args[..^1]));
        var duplicate=args.ToArray();duplicate[6]="--api";
        Assert.Throws<ArgumentException>(()=>Artifact.Command(duplicate));
    }

    private static string[] ProcessArguments(string revision,Artifact.Input[] inputs)=>
        ["recibo-artefatos-gerenciados","--commit",revision,
            "--api",inputs[0].Path,inputs[0].ExpectedSha256,"--web",inputs[1].Path,inputs[1].ExpectedSha256,
            "--infrastructure",inputs[2].Path,inputs[2].ExpectedSha256,"--application",inputs[3].Path,inputs[3].ExpectedSha256];

    private static async Task<(int Exit,string Output,string Error)> InvokeCli(string revision,string[] args)
    {
        var output=new DirectoryInfo(AppContext.BaseDirectory);
        DirectoryInfo? root=output;
        while(root is not null&&!File.Exists(Path.Combine(root.FullName,"RAC.slnx")))root=root.Parent;
        Assert.NotNull(root);
        var cli=Path.Combine(root!.FullName,"tools","RAC.MasterCli","bin",output.Parent!.Name,output.Name,"RAC.MasterCli.dll");
        Assert.True(File.Exists(cli));
        Assert.EndsWith("+"+revision,FileVersionInfo.GetVersionInfo(cli).ProductVersion);
        // Execute only the explicitly built metadata CLI, never the selected DLLs.
        var start=new ProcessStartInfo("dotnet")
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
            RedirectStandardError=true,WorkingDirectory=root.FullName
        };
        start.ArgumentList.Add(cli);
        foreach(var arg in args)start.ArgumentList.Add(arg);
        using var process=Process.Start(start)!;
        var stdout=process.StandardOutput.ReadToEndAsync();
        var stderr=process.StandardError.ReadToEndAsync();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try{await process.WaitForExitAsync(deadline.Token);}
        catch(OperationCanceledException)
        {
            if(!process.HasExited)process.Kill(entireProcessTree:true);
            await process.WaitForExitAsync();
            throw;
        }
        return (process.ExitCode,await stdout,await stderr);
    }

    private static void AssertInputsUnchanged(Artifact.Input[] inputs)
    {
        foreach(var input in inputs)Assert.Equal(input.ExpectedSha256,Hash(File.ReadAllBytes(input.Path)));
    }

    [Fact]
    public async Task Real_cli_process_observes_compiled_artifacts_and_never_accepts_release()
    {
        var (revision,inputs)=Actual();
        var (exit,stdout,stderr)=await InvokeCli(revision,ProcessArguments(revision,inputs));
        Assert.Equal(0,exit);Assert.Equal("",stderr);
        using var json=JsonDocument.Parse(stdout);
        var receipt=json.RootElement;
        Assert.Equal(2,receipt.GetProperty("SchemaVersion").GetInt32());
        Assert.Equal("MANAGED_ARTIFACT_METADATA_OBSERVED",receipt.GetProperty("Status").GetString());
        Assert.Equal(revision,receipt.GetProperty("SourceCommit").GetString());
        Assert.Equal(64,receipt.GetProperty("MigrationCount").GetInt32());
        Assert.Equal("8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0",receipt.GetProperty("Schema62Sha256").GetString());
        Assert.Equal("E6EB30D2839708C16A1A4D3BD3B65E2B4B2449ECDA9605174A4CD2A15B2D866B",receipt.GetProperty("Schema63Sha256").GetString());
        Assert.Equal("CC549D4B81554852273F257E749E0B1C15F503A0C1EC5E96D3E2BD3462BB77DF",receipt.GetProperty("Schema64Sha256").GetString());
        foreach(var flag in new[]{"ArtifactProvenanceVerified","ContainerIdentityVerified","RuntimeIntegrationVerified",
            "DatabaseSchemaVerified","ReleaseAccepted","DeploymentAuthorized","ExecutionAuthorized","TradingAuthorized"})
            Assert.False(receipt.GetProperty(flag).GetBoolean());
        var rows=receipt.GetProperty("Artifacts").EnumerateArray().ToArray();
        Assert.Equal(4,rows.Length);
        Assert.Equal(new[]{"RAC.Api","RAC.Web","RAC.Infrastructure","RAC.Application"},rows.Select(r=>r.GetProperty("AssemblyName").GetString()));
        Assert.Equal(inputs.Select(i=>i.ExpectedSha256),rows.Select(r=>r.GetProperty("Sha256").GetString()));
        Assert.All(rows,r=>
        {
            Assert.Equal(new[]{"AssemblyName","InformationalVersion","Sha256"},r.EnumerateObject().Select(p=>p.Name));
            Assert.EndsWith("+"+revision,r.GetProperty("InformationalVersion").GetString());
        });
        Assert.DoesNotContain("linux/amd64",stdout);
        Assert.DoesNotContain("imageId",stdout,StringComparison.OrdinalIgnoreCase);
        Assert.All(inputs,i=>Assert.DoesNotContain(JsonSerializer.Serialize(i.Path),stdout));
        AssertInputsUnchanged(inputs);
    }

    [Fact]
    public async Task Real_cli_process_rejects_malformed_missing_and_mismatched_artifacts_without_partial_receipt()
    {
        var (revision,inputs)=Actual();
        var normal=ProcessArguments(revision,inputs);
        var grammar="Select the exact commit and four explicit local artifact paths and SHA-256 digests.";
        var invalid="Selected managed artifact metadata or digest does not match.";
        var wrongDigest=normal.ToArray();wrongDigest[11]=new string('A',64);
        var absentPath=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"RAC.Web.dll");
        var missing=normal.ToArray();missing[7]=absentPath;
        var badOrder=normal.ToArray();badOrder[6]="--api";
        var wrongRevision=normal.ToArray();wrongRevision[2]=(revision[0]=='a'?"b":"a")+revision[1..];
        foreach(var (args,message) in new[]{(normal[..^1],grammar),(badOrder,grammar),
            (wrongDigest,invalid),(missing,invalid),(wrongRevision,invalid)})
        {
            var result=await InvokeCli(revision,args);
            Assert.NotEqual(0,result.Exit);
            Assert.Equal("",result.Output);
            Assert.Equal(message,result.Error.Trim());
            Assert.All(inputs,i=>Assert.DoesNotContain(i.Path,result.Error));
        }
        Assert.False(File.Exists(absentPath));
        AssertInputsUnchanged(inputs);
    }
}
