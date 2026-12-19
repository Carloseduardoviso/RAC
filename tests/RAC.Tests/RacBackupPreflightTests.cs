using System.Diagnostics;
using System.Text.Json;

namespace RAC.Tests;

public sealed class RacBackupPreflightTests
{
    private static string Script()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RAC.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "tools", "Backup-RacSql.ps1");
    }

    private static async Task<(int ExitCode, string Out)> Run(params string[] arguments)
    {
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[]{"-NoProfile", "-NonInteractive", "-File", Script(), "-ValidateOnly"}.Concat(arguments))
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        await error;
        return (process.ExitCode, await output);
    }

    [Fact]
    public async Task Validate_only_never_creates_backup_and_produces_unique_names()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = Path.Combine(Path.GetTempPath(), "rac-no-backup-" + Guid.NewGuid().ToString("N"));
        var first = await Run("-BackupDirectory", path);
        var second = await Run("-BackupDirectory", path);
        Assert.Equal(0, first.ExitCode);
        Assert.Equal(0, second.ExitCode);
        using var a = JsonDocument.Parse(first.Out);
        using var b = JsonDocument.Parse(second.Out);
        Assert.False(a.RootElement.GetProperty("Executed").GetBoolean());
        Assert.False(b.RootElement.GetProperty("Executed").GetBoolean());
        Assert.NotEqual(a.RootElement.GetProperty("FileName").GetString(),
            b.RootElement.GetProperty("FileName").GetString());
        Assert.False(Directory.Exists(path));
    }

    [Theory]
    [InlineData("-Database", "bad]name")]
    [InlineData("-Database", "../invalid")]
    [InlineData("-Container", "bad container")]
    [InlineData("-Container", "--option")]
    public async Task Invalid_identifiers_are_rejected_before_any_backup_side_effect(string key, string value)
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = Path.Combine(Path.GetTempPath(), "rac-no-backup-" + Guid.NewGuid().ToString("N"));
        var result = await Run("-BackupDirectory", path, key, value);
        Assert.NotEqual(0, result.ExitCode);
        Assert.False(Directory.Exists(path));
    }
}
