// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Net.NetworkInformation;

namespace Islet.Core;

public readonly record struct DiskSnapshot(string Drive, ulong FreeBytes, ulong TotalBytes)
{
    public double UsedPercent => TotalBytes == 0 ? 0 : (TotalBytes - FreeBytes) * 100.0 / TotalBytes;
}

public readonly record struct NetworkSnapshot(double DownBytesPerSecond, double UpBytesPerSecond);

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

    /// <summary>Free space on the drive Windows itself is installed on.</summary>
    public static DiskSnapshot Disk()
    {
        if (DateTime.UtcNow - _diskRead < TimeSpan.FromSeconds(30)) return _disk;

        try
        {
            var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var drive = new DriveInfo(systemRoot);

            if (drive.IsReady)
            {
                _disk = new DiskSnapshot(
                    drive.Name.TrimEnd('\\'),
                    (ulong)drive.AvailableFreeSpace,
                    (ulong)drive.TotalSize);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A drive that vanished mid-read is not worth a crash; the last
            // reading stands until the next attempt.
            Log.Write("Disk reading failed: " + ex.Message);
        }

        _diskRead = DateTime.UtcNow;
        return _disk;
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

        try
        {
            foreach (var nic in EligibleAdapters())
            {
                var stats = nic.GetIPStatistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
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

        var now = DateTime.UtcNow;

        if (_lastSample == DateTime.MinValue)
        {
            _lastSample = now;
            _lastReceived = received;
            _lastSent = sent;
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

        _network = new NetworkSnapshot(downDelta / seconds, upDelta / seconds);
        return _network;
    }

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
