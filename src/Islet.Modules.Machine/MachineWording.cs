// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Islet.Core;

namespace Islet.Modules.Machine;

/// <summary>
/// Every sentence on the "This machine" page, as a function of the facts.
///
/// Separated from the view for the usual reason and one particular one. The usual
/// reason is that a sentence built inside a control's constructor can only be
/// checked by opening a window. The particular one is that nearly every interesting
/// sentence on this page belongs to a machine that is not this one — the desktop
/// with no battery, the dock with three monitors, the board with no fan interface,
/// the laptop whose panel will not give up a brightness range. None of those can be
/// produced here. All of them can be handed to these functions.
/// </summary>
internal static class MachineWording
{
    /// <summary>
    /// Which theme brush a status gets.
    ///
    /// Absent is Muted rather than Bad on purpose: a machine without a battery is
    /// not a machine with a fault, and painting it red would turn a page meant to
    /// explain into a page that scolds. Bad is kept for
    /// <see cref="Support.Unreliable"/>, which really is the bad one — a reading
    /// that answers and lies.
    ///
    /// Colour never carries the meaning on its own; the pill has the words in it as
    /// well, which is what makes the page survive a high-contrast theme where Good
    /// and Warn are the same colour.
    /// </summary>
    internal static string BrushKey(Support level) => level switch
    {
        Support.Present => "Good",
        Support.NeedsAdministrator => "Warn",
        Support.Unreliable => "Bad",
        _ => "Muted",
    };

    /// <summary>"Laptop · 13th Gen Intel(R) Core(TM) i5-13420H · 8 cores (12 threads) · 15.6 GB usable".</summary>
    internal static string Subtitle(MachineCapabilities facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var parts = new List<string>();

        parts.Add(facts.Chassis.Kind switch
        {
            ChassisKind.Laptop => "Laptop",
            ChassisKind.Desktop => "Desktop",
            _ => "Windows PC",
        });

        if (FirmwareIdentity.Clean(facts.Processor.Name) is { } cpu) parts.Add(cpu);
        parts.Add(MachineQuestions.DescribeCores(facts.Processor.LogicalCores, facts.Processor.PhysicalCores));
        parts.Add(Memory(facts.Processor.MemoryTotalBytes));

        return string.Join("  \u00b7  ", parts);
    }

    /// <summary>
    /// "15.6 GB usable". The word is not decoration: GlobalMemoryStatusEx reports
    /// what Windows can hand out, which on this 16 GB laptop is 15.6 GB because the
    /// firmware keeps the rest. Printing "15.6 GB" beside a box someone bought as a
    /// 16 GB machine invites them to think memory has gone missing.
    /// </summary>
    internal static string Memory(ulong totalBytes) =>
        totalBytes == 0 ? "Memory not reported" : $"{SystemStats.FormatBytes(totalBytes)} usable";

    /// <summary>
    /// The line under the heading of the feature list: how many work, how many do
    /// not, and how many are still a question.
    ///
    /// Written as a count rather than a percentage because fifteen is a number a
    /// person can hold, and because "73% supported" is the sort of thing a benchmark
    /// says.
    /// </summary>
    internal static string VerdictSummary(IReadOnlyList<FeatureVerdict> verdicts)
    {
        ArgumentNullException.ThrowIfNull(verdicts);
        if (verdicts.Count == 0) return "Nothing to report.";

        var total = verdicts.Count;
        var working = verdicts.Count(v => v.Finding.Level == Support.Present);
        var absent = verdicts.Count(v => v.Finding.Level == Support.Absent);
        var elevate = verdicts.Count(v => v.Finding.Level == Support.NeedsAdministrator);
        var shaky = verdicts.Count(v => v.Finding.Level == Support.Unreliable);
        var unknown = verdicts.Count(v => v.Finding.Level == Support.Unknown);

        var tail = new List<string>();
        if (absent > 0) tail.Add($"{absent} cannot work here");
        if (shaky > 0) tail.Add(shaky == 1 ? "1 answers but cannot be trusted" : $"{shaky} answer but cannot be trusted");
        if (elevate > 0) tail.Add(elevate == 1 ? "1 needs administrator" : $"{elevate} need administrator");
        if (unknown > 0) tail.Add($"{unknown} could not be determined");

        var head = $"{working} of {total} work on this machine";
        return tail.Count == 0 ? head + "." : $"{head}. {Join(tail)}.";
    }

    /// <summary>"a, b and c" — an Oxford-free list, because these are read aloud.</summary>
    internal static string Join(IReadOnlyList<string> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        return parts.Count switch
        {
            0 => string.Empty,
            1 => Capitalise(parts[0]),
            2 => Capitalise($"{parts[0]} and {parts[1]}"),
            _ => Capitalise(string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1]),
        };
    }

    private static string Capitalise(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    /// <summary>
    /// "C: — 212 GB free of 476 GB (22% used)", or the honest sentence when the
    /// drive would not answer.
    ///
    /// <see cref="DiskSnapshot.HasReading"/> is asked first and the whole row
    /// changes shape when it is false, rather than printing "0% used", which is
    /// indistinguishable from a brand-new disk.
    /// </summary>
    internal static string Drive(DiskSnapshot drive)
    {
        if (!drive.HasReading)
            return string.IsNullOrEmpty(drive.Drive) ? "A drive would not answer" : $"{drive.Drive} would not answer";

        var culture = CultureInfo.CurrentCulture;
        return string.Create(culture,
            $"{SystemStats.FormatBytes(drive.FreeBytes)} free of {SystemStats.FormatBytes(drive.TotalBytes)} ({drive.UsedPercent:0}% used)");
    }

    /// <summary>
    /// What the battery row says — including the case this machine cannot produce,
    /// which is having none.
    /// </summary>
    internal static string Battery(BatteryStatus battery, ChassisFacts chassis)
    {
        ArgumentNullException.ThrowIfNull(chassis);

        if (battery.HasBattery)
        {
            var described = battery.Describe();
            return described.Length == 0
                ? $"{battery.PercentRemaining}%"
                : $"{battery.PercentRemaining}% \u2014 {described}";
        }

        return chassis.BatteryBayPresent == true
            ? "No battery, though the firmware reports a bay for one"
            : "No battery \u2014 this machine runs on mains only";
    }

    /// <summary>
    /// One display's row. <see cref="ScreenInfo.Label"/> already says the size, the
    /// scale and which one is primary, so this only adds what it leaves out.
    /// </summary>
    internal static string Display(ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);

        var work = screen.WorkArea;
        return $"{screen.Label}  \u00b7  work area {work.Width}\u00d7{work.Height}";
    }

    /// <summary>"Integrated", "Graphics card", or nothing we would stand behind.</summary>
    internal static string AdapterKind(GpuClass gpu) => gpu switch
    {
        GpuClass.Discrete => "Graphics card",
        GpuClass.Integrated => "Built into the processor",
        _ => "Kind not recognised",
    };

    /// <summary>
    /// When the facts were taken, as a line for the foot of the page.
    ///
    /// Shown because a capability page is a cached page: a monitor plugged in a
    /// minute ago is not in it until something asks again, and a page that hides
    /// that is a page that will one day be confidently wrong in a screenshot.
    /// </summary>
    internal static string TakenAt(DateTime takenUtc)
    {
        var local = takenUtc.ToLocalTime();
        var age = DateTime.Now - local;

        if (age < TimeSpan.FromMinutes(1)) return "Read just now.";
        if (age < TimeSpan.FromMinutes(2)) return "Read a minute ago.";
        if (age < TimeSpan.FromHours(1)) return $"Read {(int)age.TotalMinutes} minutes ago.";

        return string.Create(CultureInfo.CurrentCulture, $"Read at {local:HH:mm} on {local:d MMMM yyyy}.");
    }
}
