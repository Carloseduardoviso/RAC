using System.Diagnostics;

namespace RAC.Tests;

public sealed class RacBackupMonitorTests
{
    private static string Script()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RAC.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "tools", "Monitor-RacSqlBackup.ps1");
    }

    // All task and crypto calls are replaced in the child PowerShell process.
    // Real SHA256 comparison and the real monitor control flow are exercised.
    [Theory]
    [InlineData("missing", "SHA-256 sidecar missing")]
    [InlineData("directory", "Invalid SHA-256 sidecar size or type")]
    [InlineData("oversized", "Invalid SHA-256 sidecar size or type")]
    [InlineData("empty", "Invalid SHA-256 sidecar size or type")]
    [InlineData("malformed", "Invalid SHA-256 sidecar format")]
    [InlineData("mismatch", "SHA-256 mismatch")]
    [InlineData("matching", "SYNTHETIC_CRYPTO_GATE")]
    public async Task MonitorRequiresValidSidecarBeforeCrypto(string scenario, string expected)
    {
        if (!OperatingSystem.IsWindows()) return;
        var directory = Path.Combine(Path.GetTempPath(), "rac-monitor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var backup = Path.Combine(directory, "RAC-RAC_Isolated-synthetic.bak.enc");
            await File.WriteAllTextAsync(backup, "Synthetic ciphertext, not a real backup");
            var sidecar = backup + ".sha256";
            switch (scenario)
            {
                case "directory": Directory.CreateDirectory(sidecar); break;
                case "oversized": await File.WriteAllTextAsync(sidecar, new string('a', 257)); break;
                case "empty": await File.WriteAllBytesAsync(sidecar, []); break;
                case "malformed": await File.WriteAllTextAsync(sidecar, "not-a-hash"); break;
                case "mismatch": await File.WriteAllTextAsync(sidecar, new string('0', 64)); break;
                case "matching": await File.WriteAllTextAsync(sidecar,
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(backup))) + Environment.NewLine); break;
            }

            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                CreateNoWindow = true
            };
            start.Environment["RAC_MONITOR_TEST_SCRIPT"] = Script();
            start.Environment["RAC_MONITOR_TEST_DIRECTORY"] = directory;
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", """
                function Get-ScheduledTask { param($TaskName) [pscustomobject]@{ Name = 'synthetic' } }
                function Get-ScheduledTaskInfo { param($TaskName) [pscustomobject]@{ LastTaskResult = 0 } }
                function Import-Module { param($Name, [switch]$Force) throw 'SYNTHETIC_CRYPTO_GATE' }
                & $env:RAC_MONITOR_TEST_SCRIPT -BackupDirectory $env:RAC_MONITOR_TEST_DIRECTORY -BackupTaskName 'RAC-SYNTHETIC-ONLY'
                exit $LASTEXITCODE
                """ })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
            var output = await stdout + await stderr;
            Assert.NotEqual(0, process.ExitCode);
            var log = await File.ReadAllTextAsync(Path.Combine(directory, "backup-monitor.log"));
            Assert.Contains(expected, log);
            Assert.Contains("ERROR", log);
            Assert.DoesNotContain("MONITOR=SUCCESS", output);
            Assert.DoesNotContain("SUCCESS", log);
            if (scenario != "matching") Assert.DoesNotContain("SYNTHETIC_CRYPTO_GATE", log);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
