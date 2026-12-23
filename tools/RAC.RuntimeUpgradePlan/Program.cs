using System.Security.Cryptography;
using System.Text;

if(args is ["--verify-guards"]) return ForwardPlanGuards.Verify();
if(args is ["--generate-forward"] || args is ["--verify-disposable-upgrade","--confirm-localdb-guid"])
{
    var cwd=new DirectoryInfo(Environment.CurrentDirectory);
    if(cwd.Name!="Stage02-ForwardUpgrade" || (cwd.Attributes&FileAttributes.ReparsePoint)!=0)
        throw new InvalidOperationException("Expected detached Stage02-ForwardUpgrade checkout.");
    var plan=ForwardPlan.Create();
    var artifact=Path.Combine(cwd.FullName,"rac-runtime-forward-49-to-58.sql");
    if(args is ["--generate-forward"])
    {
        using var file=new FileStream(artifact,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(Encoding.UTF8.GetBytes(plan.Sql));
        Console.WriteLine($"FORWARD_MIGRATIONS=9 BASELINE=49 TARGET=58 BATCHES={plan.Batches.Count} SHA256={plan.Sha256}");
        return 0;
    }
    var info=new FileInfo(artifact);
    if(!info.Exists||(info.Attributes&FileAttributes.ReparsePoint)!=0||
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(artifact)))!=plan.Sha256)
        throw new InvalidOperationException("Forward artifact hash mismatch.");
    return await UpgradeFixture.Run(plan);
}
Console.WriteLine("PLAN_ONLY: pinned RAC SQL migrations 49-to-58, v2 role, no connection. Use --verify-guards, --generate-forward, or explicitly --verify-disposable-upgrade --confirm-localdb-guid only on authorized fixture.");
return 2;
