using System.Runtime.InteropServices;

namespace RAC.Infrastructure;

/// <summary>
/// Physical Windows host aggregate counters, not Docker/cgroup quotas or
/// monetary cost. No process enumeration, filesystem content or identifiers.
/// Non-Windows and unavailable counters remain unknown; GPU/VRAM unsupported.
/// </summary>
public sealed class RacWindowsHostResourceSource : IRacHostResourceSource
{
    private readonly string driveRoot;
    private readonly TimeSpan sampleWindow;
    private readonly TimeProvider clock;

    public RacWindowsHostResourceSource(string driveRoot, TimeSpan sampleWindow, TimeProvider? clock = null)
    {
        // Only an explicitly provided local drive root, no UNC, path traversal,
        // directory inspection or querying an arbitrary storage server.
        if (driveRoot is not { Length: 3 } || !char.IsAsciiLetter(driveRoot[0]) ||
            driveRoot[1] != ':' || driveRoot[2] != '\\' ||
            sampleWindow < TimeSpan.FromMilliseconds(100) || sampleWindow > TimeSpan.FromSeconds(5))
            throw new ArgumentException("Expected a local drive root and bounded sampling window.");
        this.driveRoot = driveRoot;
        this.sampleWindow = sampleWindow;
        this.clock = clock ?? TimeProvider.System;
    }

    public async Task<RacResourceHostReading> ReadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var observed = clock.GetUtcNow().ToUniversalTime();
        if (!OperatingSystem.IsWindows())
            return new("windows-host-unsupported", observed, null, null, null);
        decimal? cpu = null;
        // GetSystemTimes is restricted to the calling thread's processor group
        // on multi-group hosts; do not present a partial group as host CPU.
        if (GetActiveProcessorGroupCount() == 1 && ReadTicks() is { } start)
        {
            await Task.Delay(sampleWindow, ct);
            if (ReadTicks() is { } end)
                cpu = CpuUsagePercent(start, end);
        }
        ct.ThrowIfCancellationRequested();
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        var ram = GlobalMemoryStatusEx(ref memory) ? UsedPercent(memory.TotalPhysical, memory.AvailablePhysical) : null;
        decimal? storage = null;
        try
        {
            var drive = new DriveInfo(driveRoot);
            if (drive.DriveType == DriveType.Fixed && drive.IsReady)
            {
                var total = drive.TotalSize;
                var free = drive.AvailableFreeSpace;
                if (total > 0 && free >= 0)
                    storage = UsedPercent((ulong)total, (ulong)free);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new("windows-host-physical",observed,cpu,ram,storage);
    }

    internal readonly record struct CpuTicks(ulong Idle, ulong Kernel, ulong User);

    internal static decimal? CpuUsagePercent(CpuTicks first, CpuTicks last)
    {
        if (last.Idle < first.Idle || last.Kernel < first.Kernel || last.User < first.User) return null;
        var idle = last.Idle-first.Idle;
        var kernel = last.Kernel-first.Kernel;
        var user = last.User-first.User;
        var total = (decimal)kernel+user;
        if (total == 0 || idle > kernel) return null;
        return ((total-idle)/total)*100m;
    }

    internal static decimal? UsedPercent(ulong total, ulong available)
        => total == 0 || available > total ? null : ((decimal)(total-available)/total)*100m;

    private static CpuTicks? ReadTicks()
        => GetSystemTimes(out var idle,out var kernel,out var user)
            ? new(idle.Value,kernel.Value,user.Value) : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint Low;
        public uint High;
        public readonly ulong Value => ((ulong)High<<32)|Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out NativeFileTime idle, out NativeFileTime kernel, out NativeFileTime user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();
}
