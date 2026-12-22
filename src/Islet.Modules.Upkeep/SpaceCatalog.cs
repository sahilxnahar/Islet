// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;

namespace Islet.Modules.Upkeep;

/// <summary>Which part of the disk a row is about. Only used to group the page.</summary>
internal enum SpaceGroup
{
    /// <summary>Windows' own housekeeping: temporary files, dumps, servicing.</summary>
    Windows,

    /// <summary>Caches belonging to applications.</summary>
    Apps,

    /// <summary>Browser caches, one row per browser that is actually installed.</summary>
    Browsers,

    /// <summary>Package managers and build tools.</summary>
    Developer,

    /// <summary>Folders whose program appears to be gone, and build output.</summary>
    Leftovers,

    /// <summary>The Recycle Bin, which is its own thing and goes last.</summary>
    Bin,
}

/// <summary>What Islet can do about a row.</summary>
internal enum SpaceAction
{
    /// <summary>Islet can clear it: it is on the allowlist and reachable.</summary>
    Clear,

    /// <summary>
    /// Only Windows' own tool can clear it — the component store needs DISM, the
    /// font cache needs its service stopped first. The row shows the command and
    /// Islet does not run it and does not delete by hand instead.
    /// </summary>
    WindowsTool,

    /// <summary>
    /// Measured so the space is accounted for, and never touched. Either because
    /// deleting it would break something (the installer cache Windows repairs from)
    /// or because it is your own work (build output inside your code folders).
    /// </summary>
    LookOnly,
}

/// <summary>How much thought a row deserves before it is ticked.</summary>
internal enum SpaceCaution
{
    /// <summary>Costs nothing a person would notice. The only kind the "tick the safe ones" button touches.</summary>
    Safe,

    /// <summary>Costs something real and small: a download, a slower first build.</summary>
    Consider,

    /// <summary>Costs something a person might regret. Never pre-ticked by anything.</summary>
    Careful,
}

/// <summary>
/// One line of the disk survey, from either side of it: a folder Islet can clear,
/// a folder only Windows can clear, a folder nobody should clear, or something the
/// leftover sweep found.
///
/// The sizes are filled in by the survey rather than by the catalogue, which is why
/// they are settable and the description is not. A row with no size yet is a row
/// the page has drawn and not yet answered.
/// </summary>
internal sealed class SpaceRow
{
    internal required string Key { get; init; }

    internal required string Label { get; init; }

    /// <summary>What it is, in a sentence.</summary>
    internal required string What { get; init; }

    /// <summary>What clearing it costs. "Nothing" is an answer; silence is not.</summary>
    internal required string Cost { get; init; }

    /// <summary>Whether it comes back, and how.</summary>
    internal required string Comeback { get; init; }

    internal required SpaceGroup Group { get; init; }

    internal required SpaceAction Action { get; init; }

    internal required SpaceCaution Caution { get; init; }

    /// <summary>The catalogue entry behind a <see cref="SpaceAction.Clear"/> row.</summary>
    internal CleanupCategory? Category { get; init; }

    /// <summary>
    /// Paths the survey measures directly, without the allowlist, because nothing
    /// here is going to be deleted. Measuring is not touching.
    /// </summary>
    internal IReadOnlyList<string> MeasurePaths { get; init; } = [];

    /// <summary>
    /// Paths a leftover row would send to the Recycle Bin, each re-checked against
    /// the leftover gate at the moment of removal.
    /// </summary>
    internal IReadOnlyList<string> RecyclePaths { get; init; } = [];

    /// <summary>The command for a <see cref="SpaceAction.WindowsTool"/> row. Shown, never run.</summary>
    internal string? ManualCommand { get; init; }

    /// <summary>Why the number on this row is not quite what it looks like.</summary>
    internal string? SizeCaveat { get; init; }

    /// <summary>What makes this a leftover, or what makes it ambiguous. Shown as written.</summary>
    internal string? Evidence { get; init; }

    /// <summary>A breakdown under the row: the folders behind a total.</summary>
    internal string? Detail { get; set; }

    internal long Bytes { get; set; }

    internal int Files { get; set; }

    internal int Unreadable { get; set; }

    /// <summary>False when there is nothing here on this machine, with <see cref="Reason"/> saying so.</summary>
    internal bool Available { get; set; } = true;

    internal string? Reason { get; set; }

    /// <summary>
    /// Whether the folders are on the disk, whatever this process may do with
    /// them. A row that exists and cannot be touched is worth showing with the
    /// command; a row that is simply not here is worth one word in a footnote.
    /// </summary>
    internal bool Present { get; set; }

    /// <summary>
    /// Whether the person may tick this row at all. A row Islet cannot act on is
    /// not merely unticked, it has no box: a box that does nothing is worse than
    /// no box, because somebody will tick it and believe something happened.
    /// </summary>
    internal bool CanTick =>
        Available
        && Bytes > 0
        && (Action == SpaceAction.Clear
            || (Action == SpaceAction.LookOnly && RecyclePaths.Count > 0));

    /// <summary>
    /// Whether the "tick the safe ones" button takes it. Deliberately narrow: only
    /// a row that costs nothing, that Islet itself can clear, and that is not a
    /// leftover. Nothing found by guessing is ever ticked by a button.
    /// </summary>
    internal bool IsObviouslySafe =>
        CanTick
        && Caution == SpaceCaution.Safe
        && Action == SpaceAction.Clear
        && Group != SpaceGroup.Leftovers
        && Group != SpaceGroup.Bin;
}

/// <summary>
/// The rows that are not folders Islet may clear: the ones only Windows' own tools
/// can clear, and the ones nobody should.
///
/// They are here because "what is eating my disk" is a different question from
/// "what may I delete", and a page that only answers the second one leaves the
/// biggest things on the drive unexplained. On this machine the component store is
/// eleven gigabytes and the installer cache is nearly two; a cleanup page that
/// never mentions either is why people end up believing their disk is haunted.
///
/// Every row here is measured and none is touched. Where Windows has a tool for
/// it, the command is on the row, in full, for the person to run themselves. Islet
/// does not run it: these commands want administrator rights, several of them stop
/// a service first, and a utility that quietly elevates to delete something is the
/// thing this module is written not to be.
/// </summary>
internal static class SpaceCatalog
{
    /// <summary>Builds the measured-but-not-touched rows for this machine.</summary>
    internal static IReadOnlyList<SpaceRow> Observed()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var systemDrive = Path.GetPathRoot(windows) ?? "C:\\";

        return
        [
            new SpaceRow
            {
                Key = "component-store",
                Label = "Windows component store (WinSxS)",
                What = "Every version of every Windows component, kept so updates can be " +
                       "rolled back and features installed without the disc.",
                Cost = "Nothing while it stays. Cleaning it with DISM means the updates it " +
                       "has superseded can no longer be uninstalled.",
                Comeback = "It grows again with every update.",
                Group = SpaceGroup.Windows,
                Action = SpaceAction.WindowsTool,
                Caution = SpaceCaution.Careful,
                MeasurePaths = [Path.Combine(windows, "WinSxS")],

                // This caveat is the whole reason the row exists rather than a
                // number on a chart. Every tool that walks this folder and prints
                // the total prints a number that is roughly double the truth.
                SizeCaveat =
                    "This figure is too big, and unavoidably so. Most of what is in WinSxS is " +
                    "hard-linked into the live Windows folders, so the same bytes are counted " +
                    "here and again where they are used. Windows' own analysis is the only " +
                    "honest number, and the first command below prints it.",
                ManualCommand =
                    "Dism.exe /Online /Cleanup-Image /AnalyzeComponentStore\r\n" +
                    "Dism.exe /Online /Cleanup-Image /StartComponentCleanup",
            },
            new SpaceRow
            {
                Key = "delivery-optimization",
                Label = "Delivery Optimization cache",
                What = "Update files Windows downloaded and kept so it could hand them to " +
                       "other machines on your network.",
                Cost = "Nothing. Other machines fetch from Microsoft instead.",
                Comeback = "With the next update Windows downloads.",
                Group = SpaceGroup.Windows,
                Action = SpaceAction.WindowsTool,
                Caution = SpaceCaution.Safe,
                MeasurePaths =
                [
                    Path.Combine(windows, "SoftwareDistribution", "DeliveryOptimization"),
                    Path.Combine(windows, "ServiceProfiles", "NetworkService", "AppData", "Local",
                        "Microsoft", "Windows", "DeliveryOptimization"),
                ],
                ManualCommand = "Delete-DeliveryOptimizationCache -Force",
            },
            new SpaceRow
            {
                Key = "font-cache",
                Label = "Windows font cache",
                What = "Rendered glyphs Windows keeps so text draws without re-reading the " +
                       "font files.",
                Cost = "A slightly slower first draw of text after a restart.",
                Comeback = "By itself, immediately.",
                Group = SpaceGroup.Windows,
                Action = SpaceAction.WindowsTool,
                Caution = SpaceCaution.Safe,
                MeasurePaths =
                [
                    Path.Combine(windows, "ServiceProfiles", "LocalService", "AppData", "Local", "FontCache"),
                ],

                // A service owns these files and holds them open. Deleting them
                // from under it is how a machine ends up with no text.
                ManualCommand =
                    "net stop FontCache\r\n" +
                    "del /q /s \"%WinDir%\\ServiceProfiles\\LocalService\\AppData\\Local\\FontCache\\*\"\r\n" +
                    "net start FontCache",
            },
            new SpaceRow
            {
                Key = "windows-logs",
                Label = "Windows servicing logs",
                What = "What Windows wrote down while installing updates and components.",
                Cost = "Nothing, unless somebody is diagnosing a failed update.",
                Comeback = "With the next update.",
                Group = SpaceGroup.Windows,
                Action = SpaceAction.WindowsTool,
                Caution = SpaceCaution.Safe,
                MeasurePaths = [Path.Combine(windows, "Logs")],
                ManualCommand = "cleanmgr /d " + systemDrive.TrimEnd('\\'),
            },
            new SpaceRow
            {
                Key = "hibernation",
                Label = "Hibernation and paging files",
                What = "hiberfil.sys holds the contents of memory while the machine sleeps " +
                       "deeply; pagefile.sys and swapfile.sys are what Windows uses when " +
                       "memory runs short.",
                Cost = "Turning hibernation off means no hibernate and no fast startup. " +
                       "Shrinking the paging file costs stability under memory pressure.",
                Comeback = "Immediately, if you turn hibernation back on.",
                Group = SpaceGroup.Windows,
                Action = SpaceAction.WindowsTool,
                Caution = SpaceCaution.Careful,
                MeasurePaths =
                [
                    Path.Combine(systemDrive, "hiberfil.sys"),
                    Path.Combine(systemDrive, "pagefile.sys"),
                    Path.Combine(systemDrive, "swapfile.sys"),
                ],
                ManualCommand = "powercfg /hibernate off",
            },
            new SpaceRow
            {
                Key = "windows-installer",
                Label = "Installer cache",
                What = "The stripped-down installers Windows keeps for everything installed " +
                       "with an MSI, so those programs can be repaired, updated or removed.",
                Cost = "Deleting from here breaks repair and uninstall for the programs it " +
                       "belongs to, permanently and silently. There is no supported way to " +
                       "clean it and no command worth printing.",
                Comeback = "Not at all.",
                Group = SpaceGroup.Windows,
                Action = SpaceAction.LookOnly,
                Caution = SpaceCaution.Careful,
                MeasurePaths = [Path.Combine(windows, "Installer")],
                SizeCaveat =
                    "Shown because it is usually one of the largest folders on the drive and " +
                    "people go looking for it. It is on this page so you know what it is, not " +
                    "so you can clear it.",
            },
            new SpaceRow
            {
                Key = "package-cache",
                Label = "Visual Studio and redistributable installers",
                What = "Full copies of the installers for Visual Studio, the C++ " +
                       "redistributables and anything else that uses Microsoft's bundle " +
                       "installer, kept so those products can repair themselves.",
                Cost = "Removing them makes repair and clean uninstall of those products " +
                       "fail, and they are re-downloaded at the worst moment.",
                Comeback = "Only by downloading each installer again.",
                Group = SpaceGroup.Apps,
                Action = SpaceAction.LookOnly,
                Caution = SpaceCaution.Careful,
                MeasurePaths =
                [
                    Path.Combine(programData, "Package Cache"),
                    Path.Combine(local, "Package Cache"),
                ],
            },
        ];
    }
}
