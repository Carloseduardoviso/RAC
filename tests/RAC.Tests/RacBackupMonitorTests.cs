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
    [InlineData("disabled", "Backup task is disabled")]
    [InlineData("failed-task", "Backup task result is 1")]
    [InlineData("stale-task", "Backup task last run is stale")]
    [InlineData("future-task", "Backup task last run is in the future")]
    [InlineData("future-backup", "Latest backup timestamp is in the future")]
    [InlineData("stale-backup", "Latest backup is older than")]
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
            if (scenario == "future-backup") File.SetLastWriteTimeUtc(backup, DateTime.UtcNow.AddHours(1));
            if (scenario == "stale-backup") File.SetLastWriteTimeUtc(backup, DateTime.UtcNow.AddHours(-31));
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
            start.Environment["RAC_MONITOR_TEST_SCENARIO"] = scenario;
            start.Environment["RAC_MONITOR_TEST_DIRECTORY"] = directory;
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", """
                function Get-ScheduledTask {
                    param($TaskName)
                    $state = if ($env:RAC_MONITOR_TEST_SCENARIO -eq 'disabled') { 'Disabled' } else { 'Ready' }
                    [pscustomobject]@{ Name = 'synthetic'; State = $state }
                }
                function Get-ScheduledTaskInfo {
                    param($TaskName)
                    $result = if ($env:RAC_MONITOR_TEST_SCENARIO -eq 'failed-task') { 1 } else { 0 }
                    $last = switch ($env:RAC_MONITOR_TEST_SCENARIO) {
                        'stale-task' { (Get-Date).AddHours(-31) }
                        'future-task' { (Get-Date).AddHours(1) }
                        default { Get-Date }
                    }
                    [pscustomobject]@{ LastTaskResult = $result; LastRunTime = $last }
                }
                Microsoft.PowerShell.Core\Import-Module Microsoft.PowerShell.Utility -ErrorAction Stop
                function global:Get-FileHash { throw 'SYNTHETIC_GET_FILE_HASH_UNAVAILABLE' }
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
            Assert.True(log.Contains(expected, StringComparison.Ordinal), $"Scenario: {scenario}; expected: {expected}; actual synthetic monitor log: {log}; child output: {output}");
            Assert.Contains("ERROR", log);
            Assert.DoesNotContain("MONITOR=SUCCESS", output);
            Assert.DoesNotContain("SUCCESS", log);
            if (scenario != "matching") Assert.DoesNotContain("SYNTHETIC_CRYPTO_GATE", log);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
