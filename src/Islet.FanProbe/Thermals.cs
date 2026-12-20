// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Diagnostics;
using System.Globalization;
using System.Management;

namespace Islet.FanProbe;

/// <summary>
/// The temperatures the override is allowed to act on, and nothing else.
///
/// Two sources, because there are only two that work on this machine:
///
///   ACPI thermal zone TZ01 — the CPU-ish zone. Read through WMI here rather than
///   through the performance counter Islet.Core uses, because this process is
///   already elevated and already holds a WMI connection, and because the same
///   query carries the firmware's own trip points.
///
///   nvidia-smi — the only source of a real GPU die temperature on an RTX 2050.
///   It costs about 50 ms warm, which is why it runs on its own thread and the
///   control loop reads a cached value rather than waiting for it.
///
/// What is NOT here: BIOS command 0x23. On this board it answers 0x00000000 —
/// "ok" with a temperature of zero. A thermal limit compared against a reading
/// that is always zero is a thermal limit that never fires, which is the exact
/// shape of a safety feature that is worse than none at all. So the override does
/// not use it, and <see cref="Readings.ThermalZoneC"/> never did either.
/// </summary>
internal sealed class Thermals : IDisposable
{
    /// <summary>
    /// How old a reading may be before it stops counting as a reading.
    ///
    /// This matters more than it looks. If nvidia-smi wedges, the last GPU
    /// temperature it gave is not evidence about the GPU now — and a stale 45 °C
    /// would hold the override off through a thermal ramp. Past this age a reading
    /// becomes null, and null on both sources releases the fans.
    /// </summary>
    private static readonly TimeSpan Stale = TimeSpan.FromSeconds(12);

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stopping = new();

    private double? _gpuC;
    private DateTime _gpuAt = DateTime.MinValue;

    private double? _zoneC;
    private DateTime _zoneAt = DateTime.MinValue;

    private Thread? _poller;
    private bool _disposed;

    /// <summary>The ACPI trip points this board publishes, read once at startup.</summary>
    internal double? PassiveTripC { get; private set; }

    internal double? CriticalTripC { get; private set; }

    /// <summary>What nvidia-smi says this GPU is specified and rated for.</summary>
    internal double? GpuTargetSpecC { get; private set; }

    internal double? GpuSlowdownC { get; private set; }

    internal string? GpuError { get; private set; }

    internal void Start()
    {
        ReadTripPoints();
        ReadGpuThresholds();

        _poller = new Thread(Poll) { IsBackground = true, Name = "Islet thermals" };
        _poller.Start();
    }

    /// <summary>The current picture, with anything stale reported as missing.</summary>
    internal Temps Current()
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            return new Temps(
                GpuC: now - _gpuAt < Stale ? _gpuC : null,
                CpuZoneC: now - _zoneAt < Stale ? _zoneC : null);
        }
    }

    private void Poll()
    {
        while (!_stopping.IsCancellationRequested)
        {
            var zone = ReadThermalZone();
            if (zone is not null)
            {
                lock (_gate)
                {
                    _zoneC = zone;
                    _zoneAt = DateTime.UtcNow;
                }
            }

            var gpu = ReadGpuTemperature();
            if (gpu is not null)
            {
                lock (_gate)
                {
                    _gpuC = gpu;
                    _gpuAt = DateTime.UtcNow;
                }
            }

            // Faster than the control loop needs, so that a tick never finds a
            // reading that has only just gone stale.
            _stopping.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2));
        }
    }

    private static double? ReadThermalZone()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi", "SELECT * FROM MSAcpi_ThermalZoneTemperature");

            double? hottest = null;

            foreach (var zone in searcher.Get().Cast<ManagementObject>())
            {
                using (zone)
                {
                    var raw = Convert.ToDouble(zone["CurrentTemperature"], CultureInfo.InvariantCulture);
                    var celsius = raw / 10 - 273.15;

                    // Tenths of a kelvin. A zone that answers absolute zero is a zone
                    // that is not answering.
                    if (celsius is > 0 and < 150 && (hottest is null || celsius > hottest))
                        hottest = Math.Round(celsius, 1);
                }
            }

            return hottest;
        }
        catch (ManagementException)
        {
            return null;
        }
    }

    private void ReadTripPoints()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi", "SELECT * FROM MSAcpi_ThermalZoneTemperature");

            foreach (var zone in searcher.Get().Cast<ManagementObject>())
            {
                using (zone)
                {
                    // Separately, because a board that does not publish one of these
                    // throws on the property access — and reading them in one try
                    // block meant a missing passive trip point also hid the critical
                    // one, which is the number that actually matters.
                    PassiveTripC ??= TryProperty(zone, "PassiveTripPoint");
                    CriticalTripC ??= TryProperty(zone, "CriticalTripPoint");
                }
            }
        }
        catch (ManagementException)
        {
            // Not every board publishes them; the limits have hard-coded fallbacks.
        }
    }

    private static double? TryProperty(ManagementObject zone, string name)
    {
        try
        {
            return Tenths(zone[name]);
        }
        catch (ManagementException)
        {
            return null;
        }
    }

    private static double? Tenths(object? value)
    {
        if (value is null) return null;
        try
        {
            var raw = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            var celsius = raw / 10 - 273.15;
            return celsius is > 0 and < 200 ? Math.Round(celsius, 1) : null;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// Finds nvidia-smi. It lives in System32 on a driver install and is usually on
    /// PATH, but "usually" is not a basis for a thermal limit, so both are tried.
    /// </summary>
    private static string? NvidiaSmi()
    {
        var system32 = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "nvidia-smi.exe");

        return File.Exists(system32) ? system32 : "nvidia-smi";
    }

    private double? ReadGpuTemperature()
    {
        var text = RunNvidiaSmi("--query-gpu=temperature.gpu --format=csv,noheader,nounits");
        if (text is null) return null;

        var first = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();

        return double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var celsius)
            && celsius is > 0 and < 150
            ? celsius
            : null;
    }

    private void ReadGpuThresholds()
    {
        var text = RunNvidiaSmi("-q -d TEMPERATURE");
        if (text is null) return;

        foreach (var line in text.Split('\n'))
        {
            var parts = line.Split(':', 2);
            if (parts.Length != 2) continue;

            var name = parts[0].Trim();
            var value = parts[1].Replace("C", "", StringComparison.Ordinal).Trim();

            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var celsius))
                continue;

            if (name.Equals("GPU Target Temperature Specification", StringComparison.Ordinal))
                GpuTargetSpecC = celsius;
            else if (name.Equals("GPU Slowdown Temp", StringComparison.Ordinal))
                GpuSlowdownC = celsius;
        }
    }

    private string? RunNvidiaSmi(string arguments)
    {
        var exe = NvidiaSmi();
        if (exe is null) return null;

        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });

            if (process is null) return null;

            var output = process.StandardOutput.ReadToEnd();

            // Bounded. A hung nvidia-smi must not stall the thread that feeds the
            // thermal override — the reading simply goes stale, and stale is null.
            if (!process.WaitForExit(5000))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                GpuError = "nvidia-smi did not answer within five seconds";
                return null;
            }

            GpuError = process.ExitCode == 0 ? null : $"nvidia-smi exited with {process.ExitCode}";
            return process.ExitCode == 0 ? output : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            GpuError = ex.Message;
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _stopping.Cancel();
        _poller?.Join(TimeSpan.FromSeconds(2));
        _stopping.Dispose();
    }
}
