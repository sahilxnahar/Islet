// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;

namespace Islet.Core;

public readonly record struct SystemSnapshot(
    double CpuPercent,
    double MemoryPercent,
    ulong MemoryUsedBytes,
    ulong MemoryTotalBytes,
    TimeSpan Uptime);

/// <summary>
/// CPU and memory, read straight from Win32.
///
/// Not PerformanceCounter: it takes hundreds of milliseconds to initialise, holds
/// onto a registry-backed category list, and has a habit of throwing
/// InvalidOperationException on machines where the counters have been corrupted —
/// which, on Windows, is a surprising number of them. GetSystemTimes and
/// GlobalMemoryStatusEx are two calls, cost nothing, and cannot fail that way.
/// </summary>
public static partial class SystemStats
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
        public readonly ulong Value => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    [LibraryImport("kernel32.dll", EntryPoint = "GlobalMemoryStatusEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    // CPU usage is a rate, so it needs two samples. These hold the previous one.
    private static ulong _lastIdle;
    private static ulong _lastBusy;
    private static double _lastCpuPercent;
    private static readonly Lock Gate = new();

    public static SystemSnapshot Read()
    {
        return new SystemSnapshot(
            CpuPercent: ReadCpuPercent(),
            MemoryPercent: ReadMemory(out var used, out var total) ? used * 100.0 / total : 0,
            MemoryUsedBytes: used,
            MemoryTotalBytes: total,
            Uptime: TimeSpan.FromMilliseconds(Environment.TickCount64));
    }

    /// <summary>
    /// Percentage of CPU time spent doing work since the previous call. The very
    /// first call has nothing to compare against and reports 0 rather than a
    /// meaningless since-boot average.
    /// </summary>
    public static double ReadCpuPercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return _lastCpuPercent;

        lock (Gate)
        {
            // Kernel time already includes idle time, so busy = kernel + user - idle.
            var idleTicks = idle.Value;
            var totalTicks = kernel.Value + user.Value;
            var busyTicks = totalTicks - idleTicks;

            if (_lastIdle == 0 && _lastBusy == 0)
            {
                _lastIdle = idleTicks;
                _lastBusy = busyTicks;
                return 0;
            }

            var idleDelta = idleTicks - _lastIdle;
            var busyDelta = busyTicks - _lastBusy;

            _lastIdle = idleTicks;
            _lastBusy = busyTicks;

            var totalDelta = idleDelta + busyDelta;
            if (totalDelta == 0) return _lastCpuPercent;

            _lastCpuPercent = Math.Clamp(busyDelta * 100.0 / totalDelta, 0, 100);
            return _lastCpuPercent;
        }
    }

    private static bool ReadMemory(out ulong usedBytes, out ulong totalBytes)
    {
        var status = new MemoryStatusEx();
        status.Length = (uint)Marshal.SizeOf<MemoryStatusEx>();

        if (!GlobalMemoryStatusEx(ref status))
        {
            usedBytes = 0;
            totalBytes = 0;
            return false;
        }

        totalBytes = status.TotalPhys;
        usedBytes = status.TotalPhys - status.AvailPhys;
        return totalBytes > 0;
    }

    /// <summary>"7.4 GB", "812 MB" — short enough for a pill.</summary>
    public static string FormatBytes(ulong bytes)
    {
        const double Gb = 1024d * 1024 * 1024;
        const double Mb = 1024d * 1024;

        // Rounding decides the unit, not the raw comparison: a value a byte under a
        // gigabyte divides to 1023.99 MB, which "0" renders as "1024 MB".
        if (Math.Round(bytes / Mb) >= 1024) return $"{bytes / Gb:0.0} GB";
        return $"{bytes / Mb:0} MB";
    }
}
