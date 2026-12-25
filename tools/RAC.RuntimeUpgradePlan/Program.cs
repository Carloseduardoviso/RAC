using System.Security.Cryptography;
using System.Text;

if(args is ["--verify-guid-transport-guards"]) return GuidUpgradeTransportGuardTests.Verify();
if(args is ["--verify-guid-transport-62","--confirm-localdb-guid"]) return await GuidUpgradeTransport62.Run();
if(args is ["--verify-guards"]) return ForwardPlanGuards.Verify();
if(args is ["--verify-private-backup-copy-guards"]) return PrivateBackupCopyGuards.Verify();
if(args is [var command,var run,"--confirm-localdb-guid"]&&command is ("--verify-private-localdb-backup-58" or "--verify-private-localdb-instance-58"))
{
    if(!OperatingSystem.IsWindows())return 2;
    var cwd=new DirectoryInfo(Environment.CurrentDirectory);
    if(cwd.Name!="Stage02-ForwardBackupCopy58"||(cwd.Attributes&FileAttributes.ReparsePoint)!=0)
        throw new InvalidOperationException("Expected private backup copy checkout.");
    var identity=PrivateBackupIdentity.Create(run);
    return command=="--verify-private-localdb-instance-58"
        ?await PrivateBackupCopyFixture.ProbePrivateInstance(identity)
        :await PrivateBackupCopyFixture.Run(identity,ForwardPlan.Create(58));
}

var target=args switch
{
    ["--generate-forward"] or ["--verify-disposable-upgrade","--confirm-localdb-guid"]=>58,
    ["--generate-forward-59"] or ["--verify-disposable-upgrade-59","--confirm-localdb-guid"]=>59,
    ["--generate-forward-61"]=>61,
    ["--generate-forward-62"]=>62,
    _=>0
};
if(target!=0)
{
    var cwd=new DirectoryInfo(Environment.CurrentDirectory);
    if((target==62?cwd.Name!="Stage02-ForwardUpgrade62":target==61?cwd.Name!="Stage02-ForwardUpgrade61":target==59?cwd.Name!="Stage02-ForwardUpgrade59":
        cwd.Name is not ("Stage02-ForwardUpgrade" or "Stage02-ForwardUpgrade59")) ||
        (cwd.Attributes&FileAttributes.ReparsePoint)!=0)
        throw new InvalidOperationException("Expected explicitly versioned detached upgrade checkout.");
    var plan=ForwardPlan.Create(target);
    var artifact=Path.Combine(cwd.FullName,$"rac-runtime-forward-49-to-{target}.sql");
    if(args is ["--generate-forward"] or ["--generate-forward-59"] or ["--generate-forward-61"] or ["--generate-forward-62"])
    {
        using var file=new FileStream(artifact,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(Encoding.UTF8.GetBytes(plan.Sql));
        Console.WriteLine($"FORWARD_MIGRATIONS={target-49} BASELINE=49 TARGET={target} BATCHES={plan.Batches.Count} SHA256={plan.Sha256}");
        return 0;
    }
    var info=new FileInfo(artifact);
    if(!info.Exists||(info.Attributes&FileAttributes.ReparsePoint)!=0||
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(artifact)))!=plan.Sha256)
        throw new InvalidOperationException("Forward artifact hash mismatch.");
    return await UpgradeFixture.Run(plan,target);
}
Console.WriteLine("PLAN_ONLY: explicit pinned RAC SQL migration targets 49-to-58, 49-to-59, 49-to-61 and 49-to-62, no connection. Version 59 requires suffixed commands; default historical commands remain 58. Versions 61 and 62 support offline generation only; no 61/62 execution command or operational DB selector.");
return 2;
