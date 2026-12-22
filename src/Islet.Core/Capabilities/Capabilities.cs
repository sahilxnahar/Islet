// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;

namespace Islet.Core;

/// <summary>
/// What this machine can actually do, asked once and remembered.
///
/// Islet shows the same switches to everyone, and on any given machine several of
/// them cannot work: this laptop has one display, so every "which monitor?" setting
/// has one answer; it has no paired Bluetooth audio; its board answers the fan call
/// with a number that is not a fan speed. A desktop would have no battery at all. A
/// switch that silently does nothing is worse than one that is absent, and this is
/// the service that lets a module tell the difference.
///
/// <para><b>Where the answers come from.</b> Almost nothing here is a new way of
/// asking. The battery is <see cref="Power"/>, the displays are
/// <see cref="Screens"/>, memory is <see cref="SystemStats"/>, the drives and the
/// link are <see cref="DiskAndNetwork"/>, the fans are <see cref="Sensors"/>, the
/// GPU tool is <see cref="Temperatures"/> and the accessories are
/// <see cref="AccessoryBattery"/> — all of them probes Islet already ran every
/// second. Four questions had no existing answer and <see cref="Hardware"/> adds
/// them: the firmware's name for the machine, the real core count, whether there is
/// a lid, and which display adapters are installed. Every
/// <see cref="Finding"/> names the probe that produced it, because the point of the
/// whole exercise is being able to say <em>why</em>.</para>
///
/// <para><b>Two answers arrive through a seam</b> — Bluetooth and brightness — and
/// that is not shyness about P/Invoke. Both already have a careful implementation
/// inside a module (<c>Islet.Modules.Bluetooth</c> and <c>Islet.Modules.Display</c>)
/// and modules reference Core, not the other way round. Asking again here would mean
/// a second copy of the DDC/CI range handling and the classic-Bluetooth enumeration,
/// which is a second thing to keep true. Until something registers them the answer is
/// <see cref="Support.Unknown"/>, which is honest: nobody asked. It is emphatically
/// not <see cref="Support.Absent"/>, because a feature hidden over an unasked
/// question is a feature that vanished for no reason.</para>
///
/// <para><b>What a module does with this.</b> One line:
/// <c>Capabilities.Current.Answer(MachineQuestion.Battery).IsUsable</c>. The README
/// in <c>src/Islet.Modules.Machine</c> lists the call each module would make.</para>
/// </summary>
public static class Capabilities
{
    private static readonly Lock Gate = new();
    private static MachineCapabilities? _cached;

    /// <summary>
    /// Where the Bluetooth answer comes from. Registered by whoever can see the
    /// Bluetooth module; null until then, and null is reported as "not asked".
    /// </summary>
    public static Func<BluetoothEvidence?>? BluetoothProbe { get; set; }

    /// <summary>Where the brightness answer comes from. Same arrangement.</summary>
    public static Func<BrightnessEvidence?>? BrightnessProbe { get; set; }

    /// <summary>
    /// The answers, probed on first use and then kept.
    ///
    /// Kept because most of it cannot change while Islet runs — the board does not
    /// become a different board — and because a settings page that asks on every
    /// repaint is a settings page that enumerates the registry on every repaint.
    /// </summary>
    public static MachineCapabilities Current
    {
        get
        {
            lock (Gate)
            {
                return _cached ??= Probe();
            }
        }
    }

    /// <summary>Whether anything has been probed yet. For a page that wants to say "not yet asked".</summary>
    public static bool HasProbed
    {
        get { lock (Gate) { return _cached is not null; } }
    }

    /// <summary>
    /// Ask everything again, from scratch. Costs two registry enumerations and a
    /// device sweep, so it is what a button does, not what a timer does.
    /// </summary>
    public static MachineCapabilities Refresh()
    {
        lock (Gate)
        {
            return _cached = Probe();
        }
    }

    /// <summary>
    /// The cheap re-ask, for the things that genuinely change while a machine is on:
    /// monitors plugged and unplugged, a battery that appears when a laptop goes into
    /// a dock, a drive mounted, the network coming up, the fan helper finally being
    /// allowed to start.
    ///
    /// The firmware, the cores, the lid and the installed adapters are not asked
    /// again — none of them can change without a reboot, and the registry
    /// enumeration is the expensive half. Brightness <em>is</em> asked again,
    /// because it is a question about the screens that are attached and those are
    /// exactly what changed.
    ///
    /// Nothing here raises a UAC prompt: <see cref="Sensors.Read"/> talks to the
    /// helper if it is already up and reports nothing if it is not.
    /// </summary>
    public static MachineCapabilities Rescan()
    {
        lock (Gate)
        {
            if (_cached is not { } previous) return _cached = Probe();

            var fans = Try("fan readings", Sensors.Read, null);

            return _cached = previous with
            {
                TakenUtc = DateTime.UtcNow,
                Screens = Try("screens", Screens.All, Array.Empty<ScreenInfo>()),
                Drives = Try("drives", DiskAndNetwork.AllDrives, Array.Empty<DiskSnapshot>()),
                Battery = Try("battery", Power.Read, BatteryStatus.None),
                Network = Try("network", DiskAndNetwork.Network, default),
                Fans = fans,
                FanHelperRunning = Try("fan helper", () => Sensors.IsRunning, false),
                FanReport = Try<FanReportSummary?>("fan report", ReadFanReport, null),
                Brightness = Try<BrightnessEvidence?>("brightness", () => BrightnessProbe?.Invoke(), null),
            };
        }
    }

    private static MachineCapabilities Probe()
    {
        var logical = Environment.ProcessorCount;
        var memory = Try("memory", () => SystemStats.Read().MemoryTotalBytes, 0UL);

        return new MachineCapabilities(
            TakenUtc: DateTime.UtcNow,
            Firmware: Try("firmware", Hardware.ReadFirmware, FirmwareIdentity.Nothing),
            Processor: new ProcessorFacts(
                Name: Try<string?>("processor name", Hardware.ReadProcessorName, null),
                LogicalCores: logical,
                PhysicalCores: Try<int?>("physical cores", Hardware.ReadPhysicalCores, null),
                MemoryTotalBytes: memory),
            Chassis: Try("chassis", Hardware.ReadChassis, ChassisFacts.Unknown),
            WindowsBuild: WindowsVersion.Build,
            Adapters: Try("display adapters", Hardware.ReadAdapters, Array.Empty<DisplayAdapter>()),
            Screens: Try("screens", Screens.All, Array.Empty<ScreenInfo>()),
            Drives: Try("drives", DiskAndNetwork.AllDrives, Array.Empty<DiskSnapshot>()),
            Battery: Try("battery", Power.Read, BatteryStatus.None),
            Network: Try("network", DiskAndNetwork.Network, default),
            Fans: Try<FanReadings?>("fan readings", Sensors.Read, null),
            FanHelperRunning: Try("fan helper", () => Sensors.IsRunning, false),
            FanReport: Try<FanReportSummary?>("fan report", ReadFanReport, null),
            NvidiaToolPresent: Try("nvidia-smi", () => Temperatures.HasNvidiaGpu, false),
            AccessoryBatteries: Try("accessories", () => AccessoryBattery.Read().Count, 0),
            Bluetooth: Try<BluetoothEvidence?>("bluetooth", () => BluetoothProbe?.Invoke(), null),
            Brightness: Try<BrightnessEvidence?>("brightness", () => BrightnessProbe?.Invoke(), null));
    }

    /// <summary>
    /// The last elevated run's report, if one was ever left behind. Null when there
    /// is no report at all, which is a different thing from a report that found
    /// nothing.
    /// </summary>
    private static FanReportSummary? ReadFanReport() =>
        FanProbe.ReadReport() is { } text ? FanReportSummary.Parse(text) : null;

    /// <summary>
    /// Run one probe, and if it throws, say so and carry on with a fallback.
    ///
    /// A capability service that can itself fail to load is worse than no capability
    /// service: every module would then see Unknown for everything and the page that
    /// explains the machine would be the one page that would not open. Each probe
    /// stands alone, and a registry key that has moved costs one line in the log.
    /// </summary>
    private static T Try<T>(string what, Func<T> probe, T fallback)
    {
        try
        {
            return probe();
        }
        catch (Exception ex)
        {
            Log.Write($"capabilities: the {what} probe threw: {ex.Message}");
            return fallback;
        }
    }
}
