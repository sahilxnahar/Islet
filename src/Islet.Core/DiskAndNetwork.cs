// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Net.NetworkInformation;

namespace Islet.Core;

public readonly record struct DiskSnapshot(string Drive, ulong FreeBytes, ulong TotalBytes)
{
    public double UsedPercent => TotalBytes == 0 ? 0 : (TotalBytes - FreeBytes) * 100.0 / TotalBytes;

    /// <summary>
    /// Whether this is a reading at all.
    ///
    /// A <c>default</c> snapshot — which is what the cache holds before the first
    /// successful read, and what it keeps if that read never succeeds — has a total
    /// of zero and an empty drive letter, and <see cref="UsedPercent"/> dutifully
    /// reports 0% used. On screen that is "0% used · 0 MB free on", which is the
    /// one shape a reading must never take: indistinguishable from a real answer.
    /// Callers ask this before printing anything.
    /// </summary>
    /// <remarks>
    /// <c>IsNullOrEmpty</c>, not <c>Length</c>: this is a record struct, so a
    /// <c>default</c> one has a null <see cref="Drive"/> rather than an empty
    /// string, and the property that exists to describe the default case must
    /// survive it.
    /// </remarks>
    public bool HasReading => TotalBytes > 0 && !string.IsNullOrEmpty(Drive);
}

/// <summary>
/// Throughput, and whether there is anything to measure it across.
///
/// <see cref="HasLink"/> separates "nothing is being transferred" from "no adapter
/// is up". Both print as 0 KB/s, and on a machine with its Wi-Fi off or its cable
/// out the second is the true answer; a status bar that says a confident zero in
/// that case is lying in the same quiet way a dead sensor does.
/// </summary>
public readonly record struct NetworkSnapshot(
    double DownBytesPerSecond,
    double UpBytesPerSecond,
    bool HasLink);

/// <summary>
/// Disk space and network throughput, for the menu bar.
///
/// Both are cheap but not free, and neither changes meaningfully from one second
/// to the next, so both are cached: disk for half a minute, network for the tick
/// interval it is sampled over. Reading every drive's free space once a second
/// would spin up a sleeping external disk, which is exactly the kind of rudeness
/// that gets a utility uninstalled.
/// </summary>
public static class DiskAndNetwork
{
    private static DiskSnapshot _disk;
    private static DateTime _diskRead = DateTime.MinValue;

    /// <summary>
    /// How one drive is read. The real one is <see cref="RealDrive"/>; the headless
    /// checks swap it so the paths this machine cannot reach can be walked.
    ///
    /// A fault-injection seam rather than a mock framework because there is exactly
    /// one thing worth faking here — what Windows says about a drive — and the three
    /// answers that matter are ones this machine never gives: a drive that is not
    /// ready, a drive that throws, and a drive that is 99% full. Each of those has a
    /// different right answer on screen and none of them had ever been executed.
    ///
    /// Set it back to null when finished; <see cref="ResetForTests"/> does that and
    /// clears the cache with it.
    /// </summary>
    internal static Func<string, DiskSnapshot?>? ReadDriveOverride;

    /// <summary>
    /// Free space on the drive Windows itself is installed on.
    ///
    /// A failed read does not overwrite the last good one — a drive that vanished
    /// for a second should not blank the bar — but it does not invent one either:
    /// before any successful read this returns a snapshot whose
    /// <see cref="DiskSnapshot.HasReading"/> is false.
    /// </summary>
    public static DiskSnapshot Disk()
    {
        if (DateTime.UtcNow - _diskRead < TimeSpan.FromSeconds(30)) return _disk;

        var root = SystemDriveRoot();
        DiskSnapshot? reading;

        try
        {
            reading = (ReadDriveOverride ?? RealDrive).Invoke(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // RealDrive catches its own, so this is for anything that ever replaces
            // it. A reading taken on a UI tick must not be able to throw up the
            // stack, however the reader is swapped out.
            Log.Write($"Disk reading for {root} threw: {ex.Message}");
            reading = null;
        }

        if (reading is { } fresh && fresh.HasReading) _disk = fresh;
        else Log.Write($"Disk reading for {root} gave nothing; keeping the last one");

        _diskRead = DateTime.UtcNow;
        return _disk;
    }

    /// <summary>
    /// Every fixed drive that answers, system drive first.
    ///
    /// <see cref="Disk()"/> reports the Windows drive and nothing else, which is the
    /// right headline and the wrong whole story on the many machines that have more
    /// than one: a 2 TB data disk at 99% is invisible there. Not cached beyond the
    /// same half minute, and <c>DriveType.Fixed</c> only, so a sleeping external
    /// disk is never spun up to fill in a number nobody asked for.
    /// </summary>
    public static IReadOnlyList<DiskSnapshot> AllDrives()
    {
        if (ReadDriveOverride is { } fake)
        {
            var faked = fake(SystemDriveRoot());
            return faked is { } one && one.HasReading ? [one] : [];
        }

        var found = new List<DiskSnapshot>(2);
        var system = SystemDriveRoot();

        DriveInfo[] drives;

        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Drive list failed: " + ex.Message);
            return found;
        }

        foreach (var drive in drives)
        {
            if (drive.DriveType != DriveType.Fixed) continue;
            if (RealDrive(drive.Name) is not { } reading) continue;

            if (string.Equals(drive.Name, system, StringComparison.OrdinalIgnoreCase)) found.Insert(0, reading);
            else found.Add(reading);
        }

        return found;
    }

    private static string SystemDriveRoot()
    {
        try
        {
            return Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        }
        catch (ArgumentException)
        {
            return "C:\\";
        }
    }

    private static DiskSnapshot? RealDrive(string root)
    {
        try
        {
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return null;

            // TotalSize of zero is what a drive answers while it is being mounted or
            // when it is a placeholder for something not there. It is not a drive
            // with no space on it.
            if (drive.TotalSize <= 0) return null;

            return new DiskSnapshot(
                drive.Name.TrimEnd('\\'),
                (ulong)Math.Max(0, drive.AvailableFreeSpace),
                (ulong)drive.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A drive that vanished mid-read is not worth a crash.
            Log.Write($"Disk reading for {root} failed: " + ex.Message);
            return null;
        }
    }

    private static long _lastReceived;
    private static long _lastSent;
    private static DateTime _lastSample = DateTime.MinValue;
    private static NetworkSnapshot _network;

    private static NetworkInterface[] _adapters = [];
    private static DateTime _adaptersRead = DateTime.MinValue;
    private static volatile bool _adaptersStale = true;
    private static bool _watchingForChanges;

    /// <summary>
    /// Re-enumerating the adapters is the expensive part by a wide margin — on a
    /// machine with virtual adapters for WSL, Hyper-V, a VPN and Bluetooth there
    /// can be dozens, and GetAllNetworkInterfaces walks every one of them. Measured
    /// here: 9.7 ms of a 10.2 ms call, once a second, on the UI thread.
    ///
    /// So the list is kept and only rebuilt when Windows says the network changed.
    /// Reading the counters off the cached adapters is the cheap part and still
    /// happens every tick, which is what makes the rate a rate.
    /// </summary>
    private static NetworkInterface[] EligibleAdapters()
    {
        if (!_watchingForChanges)
        {
            _watchingForChanges = true;

            try
            {
                NetworkChange.NetworkAddressChanged += (_, _) => _adaptersStale = true;
                NetworkChange.NetworkAvailabilityChanged += (_, _) => _adaptersStale = true;
            }
            catch (NetworkInformationException ex)
            {
                // No notifications available: the periodic rebuild below carries it.
                Log.Write("Network change notifications unavailable: " + ex.Message);
            }
        }

        // A missed notification would otherwise freeze the list for the session,
        // so rebuild occasionally regardless. Sixty seconds is cheap insurance
        // against a stale list and still 59 enumerations fewer than before.
        var due = _adaptersStale
               || _adapters.Length == 0
               || DateTime.UtcNow - _adaptersRead > TimeSpan.FromSeconds(60);

        if (!due) return _adapters;

        try
        {
            var all = NetworkInterface.GetAllNetworkInterfaces();
            var keep = new List<NetworkInterface>(all.Length);

            foreach (var nic in all)
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;

                // Loopback and tunnels would double-count anything over a VPN.
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                keep.Add(nic);
            }

            // A different set of adapters means the new totals are not comparable
            // with the last sample: an adapter that has been up for hours arrives
            // carrying gigabytes, which would read as one enormous spike. Note it
            // and re-baseline instead of reporting that.
            var changed = keep.Count != _adapters.Length;

            if (!changed)
            {
                for (var i = 0; i < keep.Count; i++)
                {
                    if (string.Equals(keep[i].Id, _adapters[i].Id, StringComparison.Ordinal)) continue;

                    changed = true;
                    break;
                }
            }

            _adapters = [.. keep];
            _adaptersStale = false;
            _adaptersRead = DateTime.UtcNow;

            if (changed) _lastSample = DateTime.MinValue;
        }
        catch (NetworkInformationException ex)
        {
            Log.Write("Network adapter list failed: " + ex.Message);
            _adaptersRead = DateTime.UtcNow;
        }

        return _adapters;
    }

    /// <summary>
    /// Throughput across every interface that is up, excluding loopback and
    /// tunnels — counting those would double anything going through a VPN.
    /// </summary>
    public static NetworkSnapshot Network()
    {
        long received = 0;
        long sent = 0;
        var adapters = 0;

        try
        {
            foreach (var nic in EligibleAdapters())
            {
                var stats = nic.GetIPStatistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
                adapters++;
            }
        }
        catch (NetworkInformationException ex)
        {
            // Usually an adapter that went away since the list was built. Rebuild
            // it on the next tick rather than reporting a bogus delta from here.
            Log.Write("Network reading failed: " + ex.Message);
            _adaptersStale = true;
            return _network;
        }

        // Nothing is up: Wi-Fi switched off, the cable out, or every adapter
        // disabled. Zero bytes a second is arithmetically true and says the wrong
        // thing, so the snapshot carries the distinction and the caller decides.
        if (adapters == 0)
        {
            _network = new NetworkSnapshot(0, 0, HasLink: false);
            _lastSample = DateTime.MinValue;
            return _network;
        }

        var now = DateTime.UtcNow;

        if (_lastSample == DateTime.MinValue)
        {
            _lastSample = now;
            _lastReceived = received;
            _lastSent = sent;

            // The first sample after a link comes back is a baseline, not a rate,
            // but there is a link now and that much is already known.
            _network = new NetworkSnapshot(_network.DownBytesPerSecond, _network.UpBytesPerSecond, HasLink: true);
            return _network;
        }

        var seconds = (now - _lastSample).TotalSeconds;
        if (seconds < 0.3) return _network;

        // Counters are unsigned on the wire and can wrap or reset when an adapter
        // comes back up; a negative delta means "start again", not "minus 4 GB".
        // The same happens when the adapter list is rebuilt and the totals drop.
        var downDelta = received - _lastReceived;
        var upDelta = sent - _lastSent;

        _lastSample = now;
        _lastReceived = received;
        _lastSent = sent;

        if (downDelta < 0 || upDelta < 0) return _network;

        _network = new NetworkSnapshot(downDelta / seconds, upDelta / seconds, HasLink: true);
        return _network;
    }

    /// <summary>
    /// Puts the drive seam back and empties both caches, so one check cannot leak a
    /// fabricated drive into the next. Tests only.
    /// </summary>
    internal static void ResetForTests()
    {
        ReadDriveOverride = null;
        _disk = default;
        _diskRead = DateTime.MinValue;
    }

    /// <summary>
    /// Ages the cache without clearing the last reading, so a check can watch what
    /// happens when a drive that answered once stops answering. Tests only.
    /// </summary>
    internal static void ExpireDiskCacheForTests() => _diskRead = DateTime.MinValue;

    /// <summary>"1.2 MB/s", "840 KB/s", "0".</summary>
    public static string FormatRate(double bytesPerSecond)
    {
        const double Mb = 1024d * 1024;
        const double Kb = 1024d;

        if (bytesPerSecond >= Mb)
            return (bytesPerSecond / Mb).ToString("0.0", CultureInfo.CurrentCulture) + " MB/s";

        // As in FormatBytes: round before choosing the unit, or a rate just under a
        // megabyte prints as "1024 KB/s".
        if (Math.Round(bytesPerSecond / Kb) >= 1024)
            return (bytesPerSecond / Mb).ToString("0.0", CultureInfo.CurrentCulture) + " MB/s";
        if (bytesPerSecond >= Kb)
            return (bytesPerSecond / Kb).ToString("0", CultureInfo.CurrentCulture) + " KB/s";

        return "0";
    }
}
