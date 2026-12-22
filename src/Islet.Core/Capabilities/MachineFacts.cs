// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Islet.Core;

/// <summary>
/// How well this machine can do one particular thing.
///
/// Five values rather than a bool, because the three in the middle are the ones a
/// switch gets wrong. "Needs administrator" is not "no" — the answer exists and is
/// one UAC prompt away. "Could not tell" is not "no" either, and a feature hidden
/// on an unasked question is a feature that vanished for no reason. And
/// <see cref="Unreliable"/> exists because of this very laptop: its board answers
/// the fan-level call with a number that does not track temperature, which is worse
/// than refusing, since refusing is at least visible.
/// </summary>
public enum Support
{
    /// <summary>Nobody asked, or the probe could not say. Never draw this as "no".</summary>
    Unknown = 0,

    /// <summary>Asked, and the thing is there and answers.</summary>
    Present = 1,

    /// <summary>Asked, and it is genuinely not there.</summary>
    Absent = 2,

    /// <summary>There, but behind a UAC prompt nobody has accepted yet.</summary>
    NeedsAdministrator = 3,

    /// <summary>It answers, and the answer cannot be trusted. The worst case to ship.</summary>
    Unreliable = 4,
}

/// <summary>
/// One answer, with the probe that produced it.
///
/// <paramref name="Probe"/> is not decoration. The whole point of this service is
/// that a missing switch can be explained, and "because Islet guessed" is not an
/// explanation. Every finding names the call, file or file-on-disk it came from, and
/// the "This machine" page prints it.
/// </summary>
/// <param name="Level">How well this machine can do it.</param>
/// <param name="Probe">Where the answer came from — a Win32 call, a Core type, a report file.</param>
/// <param name="Detail">One sentence a person can read, saying what was found and why it means that.</param>
public readonly record struct Finding(Support Level, string Probe, string Detail)
{
    public static Finding Yes(string probe, string detail) => new(Support.Present, probe, detail);

    public static Finding No(string probe, string detail) => new(Support.Absent, probe, detail);

    public static Finding Elevate(string probe, string detail) => new(Support.NeedsAdministrator, probe, detail);

    public static Finding Shaky(string probe, string detail) => new(Support.Unreliable, probe, detail);

    public static Finding Unsure(string probe, string detail) => new(Support.Unknown, probe, detail);

    /// <summary>True only when a feature resting on this would actually work.</summary>
    public bool IsUsable => Level == Support.Present;

    /// <summary>The two or three words that go next to the row.</summary>
    public string Headline => Level switch
    {
        Support.Present => "Supported",
        Support.Absent => "Not on this machine",
        Support.NeedsAdministrator => "Needs administrator",
        Support.Unreliable => "Answers, but not reliably",
        _ => "Could not tell",
    };
}

/// <summary>
/// What the firmware calls this computer.
///
/// Read from <c>HKLM\HARDWARE\DESCRIPTION\System\BIOS</c>, which Windows fills in
/// from SMBIOS at boot. Not WMI: <c>Win32_ComputerSystem</c> answers the same
/// question by starting a WMI query that takes tens of milliseconds and can hang on
/// a machine with a sick WMI repository, and this is three registry reads.
///
/// Every field is nullable because every field is a string a vendor filled in, and
/// vendors leave them blank. "To Be Filled By O.E.M." is a real value shipped on a
/// large number of desktop boards, and <see cref="Clean"/> throws it away.
/// </summary>
public sealed record FirmwareIdentity(
    string? Manufacturer,
    string? Model,
    string? Family,
    string? BoardManufacturer,
    string? Board,
    string? BoardVersion,
    string? BiosVendor,
    string? BiosVersion,
    string? BiosDate)
{
    public static FirmwareIdentity Nothing { get; } =
        new(null, null, null, null, null, null, null, null, null);

    /// <summary>
    /// Placeholders vendors ship in SMBIOS when nobody filled the field in. Compared
    /// case-insensitively and after trimming; the list is short because it only has
    /// to cover what is actually common, and anything unrecognised is shown as-is
    /// rather than hidden.
    /// </summary>
    private static readonly string[] Placeholders =
    [
        "to be filled by o.e.m.",
        "to be filled by oem",
        "system product name",
        "system manufacturer",
        "default string",
        "oem",
        "none",
        "not applicable",
        "not specified",
        "n/a",
        "o.e.m.",
        "unknown",
    ];

    /// <summary>
    /// A vendor string, or null when it is blank or one of the known placeholders.
    /// Pure, so the placeholder list can be checked without owning such a board.
    /// </summary>
    public static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        foreach (var placeholder in Placeholders)
        {
            if (string.Equals(trimmed, placeholder, StringComparison.OrdinalIgnoreCase)) return null;
        }

        return trimmed;
    }

    /// <summary>
    /// The one line that names the machine — "Victus by HP Gaming Laptop 15-fa1xxx".
    ///
    /// The maker is only put in front when the model does not already contain it,
    /// which on this laptop it does twice over. "HP HP Victus by HP Gaming Laptop"
    /// is what the naive version prints, and it is the sort of detail that makes a
    /// page look like it was never read.
    /// </summary>
    public static string DescribeModel(string? manufacturer, string? model)
    {
        var maker = Clean(manufacturer);
        var name = Clean(model);

        if (name is null) return maker ?? "Unnamed machine";
        if (maker is null) return name;

        return name.Contains(maker, StringComparison.OrdinalIgnoreCase) ? name : $"{maker} {name}";
    }

    public string ModelLine => DescribeModel(Manufacturer, Model);

    /// <summary>"8BB2 (HP), version 63.43" — or as much of it as the vendor wrote.</summary>
    public string BoardLine
    {
        get
        {
            var board = Clean(Board);
            if (board is null) return "Not reported";

            var maker = Clean(BoardManufacturer);
            var version = Clean(BoardVersion);

            var line = maker is null || board.Contains(maker, StringComparison.OrdinalIgnoreCase)
                ? board
                : $"{board} ({maker})";

            return version is null ? line : $"{line}, version {version}";
        }
    }

    /// <summary>"F.23 (AMI), 03/30/2026".</summary>
    public string BiosLine
    {
        get
        {
            var version = Clean(BiosVersion);
            if (version is null) return "Not reported";

            var vendor = Clean(BiosVendor);
            var date = Clean(BiosDate);

            var line = vendor is null ? version : $"{version} ({vendor})";
            return date is null ? line : $"{line}, {date}";
        }
    }
}

/// <summary>Processor and memory, as counted rather than as advertised.</summary>
/// <param name="Name">The brand string from the registry, e.g. "13th Gen Intel(R) Core(TM) i5-13420H".</param>
/// <param name="LogicalCores">What Windows schedules on. <c>Environment.ProcessorCount</c>.</param>
/// <param name="PhysicalCores">
/// Counted from GetLogicalProcessorInformationEx, or null when that call failed. On a
/// modern Intel laptop these differ twice over — hyper-threading and efficiency cores
/// — so "12 cores" is a different claim from "8 cores", and only one of them is true.
/// </param>
/// <param name="MemoryTotalBytes">Installed RAM as GlobalMemoryStatusEx reports it.</param>
public sealed record ProcessorFacts(string? Name, int LogicalCores, int? PhysicalCores, ulong MemoryTotalBytes);

public enum GpuClass
{
    Unknown = 0,
    Integrated = 1,
    Discrete = 2,
}

/// <summary>One display adapter, as its driver describes itself in the registry.</summary>
public sealed record DisplayAdapter(string Name, string? Provider, GpuClass Class);

public enum ChassisKind
{
    Unknown = 0,
    Laptop = 1,
    Desktop = 2,
}

/// <summary>
/// Laptop or desktop, and what made us think so.
///
/// The evidence is a lid and a battery bay, from
/// <c>CallNtPowerInformation(SystemPowerCapabilities)</c> — not the SMBIOS chassis
/// type, which is a number a vendor types in and gets wrong often enough that
/// "Desktop" appears on laptops. A lid is a hinge: firmware does not report one on a
/// tower.
/// </summary>
public sealed record ChassisFacts(bool? LidPresent, bool? BatteryBayPresent, ChassisKind Kind, string Evidence)
{
    public static ChassisFacts Unknown { get; } =
        new(null, null, ChassisKind.Unknown, "Windows did not answer CallNtPowerInformation.");

    /// <summary>
    /// The rule, separated so a desktop's answers can be posed to it without owning
    /// a desktop. A lid decides it; failing that a battery bay suggests a laptop;
    /// neither means a tower, and a machine that answered nothing stays unknown.
    /// </summary>
    public static ChassisFacts From(bool? lid, bool? batteryBay)
    {
        if (lid is null && batteryBay is null) return Unknown;

        if (lid == true)
            return new ChassisFacts(lid, batteryBay, ChassisKind.Laptop, "The firmware reports a lid, so there is a hinge.");

        if (batteryBay == true)
            return new ChassisFacts(lid, batteryBay, ChassisKind.Laptop, "No lid reported, but there is a battery bay.");

        return new ChassisFacts(lid, batteryBay, ChassisKind.Desktop, "The firmware reports neither a lid nor a battery bay.");
    }
}

/// <summary>Bluetooth, as the Bluetooth module sees it. Supplied through a seam; see <see cref="Capabilities"/>.</summary>
/// <param name="HasRadio">Whether BluetoothFindFirstRadio found one.</param>
/// <param name="Paired">How many classic-Bluetooth devices are paired.</param>
/// <param name="PairedAudio">How many of those are headsets, headphones or speakers.</param>
/// <param name="Probe">What to print as the evidence.</param>
public sealed record BluetoothEvidence(bool HasRadio, int Paired, int PairedAudio, string Probe);

/// <summary>Brightness, as the Display module sees it. Supplied through a seam.</summary>
/// <param name="ScreensAsked">How many screens were interrogated.</param>
/// <param name="Adjustable">How many answered with a real backlight range.</param>
/// <param name="Probe">What to print as the evidence.</param>
public sealed record BrightnessEvidence(int ScreensAsked, int Adjustable, string Probe);

/// <summary>
/// Everything Islet knows about the machine it is running on, taken at one moment.
///
/// A record, and deliberately dumb: every field is a value somebody else measured,
/// so a check can build one by hand and ask it the questions a real machine cannot
/// be made to ask. That is the whole reason this type exists separately from the
/// probes in <see cref="Capabilities"/> — there is one laptop here and most of the
/// interesting answers belong to machines it is not.
/// </summary>
public sealed record MachineCapabilities(
    DateTime TakenUtc,
    FirmwareIdentity Firmware,
    ProcessorFacts Processor,
    ChassisFacts Chassis,
    int WindowsBuild,
    IReadOnlyList<DisplayAdapter> Adapters,
    IReadOnlyList<ScreenInfo> Screens,
    IReadOnlyList<DiskSnapshot> Drives,
    BatteryStatus Battery,
    NetworkSnapshot Network,
    FanReadings? Fans,
    bool FanHelperRunning,
    FanReportSummary? FanReport,
    bool NvidiaToolPresent,
    int AccessoryBatteries,
    BluetoothEvidence? Bluetooth,
    BrightnessEvidence? Brightness)
{
    /// <summary>
    /// The answers, derived from the facts above by pure code in
    /// <see cref="MachineQuestions"/>. Rebuilt on each call: a dozen small records,
    /// cheaper than the bug where a cached dictionary survives a <c>with</c>
    /// expression and reports yesterday's monitor count.
    /// </summary>
    public IReadOnlyDictionary<MachineQuestion, Finding> Answers => MachineQuestions.Answer(this);

    public Finding Answer(MachineQuestion question) =>
        MachineQuestions.AnswerOne(this, question);
}
