// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Runtime.InteropServices;
using Islet.Core;

namespace Islet.Modules.MenuBar;

/// <summary>
/// One drive, as the bar sees it.
///
/// Everything measurable is nullable and null means the drive did not answer,
/// never that the answer was zero. A drive that has stopped responding is not a
/// drive at 0% — it is a drive with nothing to say, and it leaves the bar.
/// </summary>
/// <param name="Letter">"C", "D" — the identifier a person actually uses.</param>
internal sealed record DriveSample(
    string Letter,
    double? UsedPercent,
    ulong FreeBytes,
    ulong TotalBytes,
    double? ReadBytesPerSecond,
    double? WriteBytesPerSecond);

/// <summary>
/// Per-drive space and throughput.
///
/// <see cref="Islet.Core.DiskAndNetwork"/> answers for the system drive alone,
/// which on a machine with an NVMe system disk and anything else attached is a
/// confident answer to the wrong question. This asks every fixed drive.
///
/// Throughput comes from IOCTL_DISK_PERFORMANCE on the volume. Two things about
/// that are worth writing down, because both cost an hour to find out:
///
///   * The volume is opened with **zero** desired access, the same trick
///     <c>Temperatures.StorageTemperature</c> uses. The IOCTL is FILE_ANY_ACCESS
///     and asking for GENERIC_READ on a volume is what forces a UAC prompt. With
///     no access requested it answers an ordinary user.
///
///   * DISK_PERFORMANCE ends in <c>WCHAR StorageManagerName[8]</c>. A
///     <c>ByValTStr</c> field marshals as ANSI unless the struct says otherwise,
///     which makes the struct eight bytes short, and the IOCTL rejects a buffer
///     of the wrong size with ERROR_INVALID_PARAMETER — error 87, which reads
///     like the volume path is wrong and is not. Hence CharSet.Unicode below.
///
/// The counters are cumulative since boot, so a rate needs two samples. The
/// first call on a drive reports null rather than zero: there is genuinely no
/// rate yet, and a zero would be a lie that looks like an idle disk.
/// </summary>
internal static class Drives
{
    private sealed record Counters(long Read, long Written, long QueryTime);

    private static readonly Dictionary<string, Counters> Previous = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock Gate = new();

    /// <summary>
    /// Every fixed drive that is ready, with its space and — if
    /// <paramref name="withThroughput"/> — its read and write rates.
    ///
    /// A drive that throws or is not ready is simply absent from the result. The
    /// caller cannot tell it apart from a drive that was never there, which is
    /// correct: in both cases there is nothing honest to put on the bar.
    /// </summary>
    internal static IReadOnlyList<DriveSample> Read(bool withThroughput)
    {
        var drives = new List<DriveSample>(4);

        DriveInfo[] all;

        try
        {
            all = DriveInfo.GetDrives();
        }
        catch (IOException ex)
        {
            Log.Write("menu bar: cannot list drives — " + ex.Message);
            return drives;
        }

        foreach (var drive in all)
        {
            // Fixed only. A DVD drive and a mounted phone are not what anybody
            // means by "how full is my disk", and a network drive would put a
            // round trip on a timer that runs every second.
            if (drive.DriveType != DriveType.Fixed) continue;

            string letter;
            ulong free;
            ulong total;

            try
            {
                if (!drive.IsReady) continue;

                letter = drive.Name.TrimEnd('\\', ':');
                free = (ulong)Math.Max(0, drive.AvailableFreeSpace);
                total = (ulong)Math.Max(0, drive.TotalSize);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Removed, or locked by BitLocker mid-read. Not a crash, and not
                // a drive at zero either: it just is not on the bar this tick.
                continue;
            }

            if (total == 0) continue;

            var used = (total - free) * 100.0 / total;

            double? read = null;
            double? written = null;

            if (withThroughput) (read, written) = Throughput(letter);

            drives.Add(new DriveSample(letter, used, free, total, read, written));
        }

        // Stable order, so the row does not reshuffle itself between ticks.
        drives.Sort(static (a, b) => string.CompareOrdinal(a.Letter, b.Letter));
        return drives;
    }

    /// <summary>Bytes per second since the previous call, or null if there was not one.</summary>
    private static (double? Read, double? Written) Throughput(string letter)
    {
        if (!Query(letter, out var now)) return (null, null);

        lock (Gate)
        {
            if (!Previous.TryGetValue(letter, out var before))
            {
                Previous[letter] = now;
                return (null, null);
            }

            Previous[letter] = now;

            // QueryTime is a performance counter in 100 ns units, taken by the
            // driver at the moment it answered — a better clock for this than
            // anything measured on our side of the call.
            var seconds = (now.QueryTime - before.QueryTime) / 1e7;
            if (seconds <= 0) return (null, null);

            var read = now.Read - before.Read;
            var written = now.Written - before.Written;

            // Counters that went backwards mean the volume was remounted and the
            // driver started again from zero. One null tick beats a vast spike.
            if (read < 0 || written < 0) return (null, null);

            return (read / seconds, written / seconds);
        }
    }

    private static bool Query(string letter, out Counters counters)
    {
        counters = new Counters(0, 0, 0);

        var handle = CreateFileW(
            @"\\.\" + letter + ":",
            desiredAccess: 0,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);

        if (handle == InvalidHandle) return false;

        try
        {
            if (!DeviceIoControl(handle, IoctlDiskPerformance, IntPtr.Zero, 0,
                    out var performance, (uint)Marshal.SizeOf<DiskPerformance>(), out _, IntPtr.Zero))
            {
                return false;
            }

            counters = new Counters(performance.BytesRead, performance.BytesWritten, performance.QueryTime);
            return true;
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    /// <summary>Forgets the previous sample, so the next one starts a fresh rate.</summary>
    internal static void Reset()
    {
        lock (Gate) Previous.Clear();
    }

    // ------------------------------------------------------------------
    // Interop
    // ------------------------------------------------------------------

    private static readonly IntPtr InvalidHandle = new(-1);

    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;

    /// <summary>CTL_CODE(IOCTL_DISK_BASE, 0x0008, METHOD_BUFFERED, FILE_ANY_ACCESS).</summary>
    private const uint IoctlDiskPerformance = 0x00070020;

    /// <summary>
    /// DISK_PERFORMANCE. CharSet.Unicode is load-bearing — see the class comment.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DiskPerformance
    {
        public long BytesRead;
        public long BytesWritten;
        public long ReadTime;
        public long WriteTime;
        public long IdleTime;
        public uint ReadCount;
        public uint WriteCount;
        public uint QueueDepth;
        public uint SplitCount;
        public long QueryTime;
        public uint StorageDeviceNumber;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8)]
        public string StorageManagerName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string fileName, uint desiredAccess, uint shareMode, IntPtr security,
        uint creationDisposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr device, uint code, IntPtr input, uint inputSize,
        out DiskPerformance output, uint outputSize, out uint returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
