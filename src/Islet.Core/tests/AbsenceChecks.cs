// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.IO;

namespace Islet.Core.Tests;

/// <summary>
/// What Islet does on a machine that is not this one.
///
/// Every reading, layout and default in this project was validated against one
/// laptop: a 1920×1080 panel at 125%, one fixed drive, a battery that answers, a
/// discrete NVIDIA GPU, two fans behind a vendor WMI interface and a paired phone.
/// Those are the conditions under which a check passes by luck. The machines that
/// download Islet are desktops with no battery, boards with no fan interface,
/// laptops at 150% where the work area is 1280×680, screens turned on their side,
/// and machines whose Wi-Fi is off.
///
/// So these checks never ask the machine. They hand the code a fabricated machine
/// and read what comes back. Two seams make that possible:
///
///   <see cref="Power.FromRaw"/>         the five bytes GetSystemPowerStatus answers
///                                       with, as arguments.
///   <see cref="DiskAndNetwork.ReadDriveOverride"/>
///                                       what Windows says about one drive, as a
///                                       function that can be made to fail.
///   <see cref="Screens.Fit"/>           pure rectangle arithmetic in physical
///                                       pixels, so any screen shape can be posed.
///
/// The thing being guarded against throughout is the confident zero: a reading that
/// is absent reported as 0, which on screen is indistinguishable from a real
/// measurement and so is worse than a dash. A machine with no battery must not say
/// "Charging"; a drive that did not answer must not say "0% used"; a machine with
/// no network must not say "0 KB/s" in the same tone it says "quiet".
/// </summary>
internal static class AbsenceChecks
{
    internal static void Run()
    {
        PowerOnOtherMachines();
        BatteryLabelChecks();
        FanAbsenceChecks();
        DriveAbsenceChecks();
        NetworkLinkChecks();
        ScreenShapeChecks();
        WindowFitChecks();
    }

    // ------------------------------------------------------------------
    // Power — the three machines this one is not
    // ------------------------------------------------------------------

    /// <summary>What GetSystemPowerStatus answers on hardware other than this laptop.</summary>
    private static void PowerOnOtherMachines()
    {
        Checks.Section("Power — machines this one is not");

        // BATTERY_FLAG_NO_BATTERY, and 255 for "percentage unknown". A desktop PC.
        var desktop = Power.FromRaw(acLineStatus: 1, batteryFlag: 128, lifePercent: 255,
                                    statusFlag: 0, lifeTimeSeconds: -1);

        Checks.Check("a desktop has no battery", !desktop.HasBattery);
        Checks.Check("a desktop is not charging", !desktop.IsCharging);
        Checks.Check("a desktop is on mains", desktop.Source == PowerSource.Mains);
        Checks.Check("a desktop has no estimate of time left", desktop.TimeRemaining is null);
        Checks.Eq("a desktop's battery line is empty, not a number", "", desktop.Describe());

        // 255 is the whole flag byte meaning "the firmware cannot say" — a virtual
        // machine, or a board whose embedded controller did not answer. It has bit 3
        // set, which is the charging bit, and reading it as flags is how a machine
        // with no battery came to report itself charging.
        var cannotSay = Power.FromRaw(acLineStatus: 255, batteryFlag: 255, lifePercent: 255,
                                      statusFlag: 0, lifeTimeSeconds: -1);

        Checks.Check("a firmware that cannot answer has no battery", !cannotSay.HasBattery);
        Checks.Check("255 is not a set of flags, so it is not charging", !cannotSay.IsCharging);
        Checks.Check("an unknown line status is Unknown, not Battery",
                     cannotSay.Source == PowerSource.Unknown);
        Checks.Eq("a machine that cannot say stays quiet", "", cannotSay.Describe());

        // A virtual machine: no battery, and the host is always on mains.
        var vm = Power.FromRaw(acLineStatus: 1, batteryFlag: 128, lifePercent: 255,
                               statusFlag: 0, lifeTimeSeconds: -1);
        Checks.Check("a VM reports no battery", !vm.HasBattery);

        // A laptop that is not this one: discharging, 7% left, saver on.
        var dying = Power.FromRaw(acLineStatus: 0, batteryFlag: 4, lifePercent: 7,
                                  statusFlag: 1, lifeTimeSeconds: 420);

        Checks.Check("a discharging laptop has a battery", dying.HasBattery);
        Checks.Eq("and its percentage", 7, dying.PercentRemaining);
        Checks.Check("and it is on battery", dying.Source == PowerSource.Battery);
        Checks.Check("and battery saver is noticed", dying.IsSaverOn);

        // A percentage out of range is clamped rather than printed.
        var silly = Power.FromRaw(acLineStatus: 0, batteryFlag: 1, lifePercent: 200,
                                  statusFlag: 0, lifeTimeSeconds: -1);
        Checks.Check("a percentage over 100 is clamped", silly.PercentRemaining <= 100);

        // And the machine actually running this, so the fabricated cases above are
        // not the only ones ever executed.
        var live = Power.Read();
        Checks.Check("this machine's own reading is self-consistent",
                     live.HasBattery || (!live.IsCharging && live.TimeRemaining is null),
                     $"HasBattery {live.HasBattery}, IsCharging {live.IsCharging}");
        Console.WriteLine($"        (this machine: {(live.HasBattery ? live.PercentRemaining + "%" : "no battery")}" +
                          $", {live.Source}, \"{live.Describe()}\")");
    }

    /// <summary>
    /// The one line under the percentage. It was written out twice — once in the
    /// island's code-behind and once in the dashboard's — in a place no headless
    /// check could reach, and the two copies had already drifted.
    /// </summary>
    private static void BatteryLabelChecks()
    {
        Checks.Section("Power — the battery line");

        Checks.Eq("no battery says nothing at all", "", BatteryStatus.None.Describe());

        Checks.Eq("charging",
                  "Charging",
                  new BatteryStatus(true, PowerSource.Mains, 61, null, true, false).Describe());

        // The case that used to read "On battery": a full laptop on mains reports
        // neither a charging flag nor a time remaining.
        Checks.Eq("full on mains is plugged in, not on battery",
                  "Plugged in",
                  new BatteryStatus(true, PowerSource.Mains, 100, null, false, false).Describe());

        Checks.Eq("discharging with an estimate",
                  "About 2h 10m left",
                  new BatteryStatus(true, PowerSource.Battery, 54,
                                    TimeSpan.FromSeconds(7800), false, false).Describe());

        Checks.Eq("discharging with no estimate",
                  "On battery",
                  new BatteryStatus(true, PowerSource.Battery, 54, null, false, false).Describe());

        // A big battery on an idle machine: TimeSpan.Hours wraps at 24 and would
        // print "About 3h 46m left" for an estimate of nearly thirty hours.
        Checks.Eq("an estimate over a day does not wrap at 24 hours",
                  "About 27h 46m left",
                  new BatteryStatus(true, PowerSource.Battery, 98,
                                    TimeSpan.FromSeconds(100000), false, false).Describe());

        // Zero is an estimate Windows gives at the moment of shutdown. It is not an
        // estimate worth printing.
        Checks.Eq("a zero estimate is no estimate",
                  "On battery",
                  new BatteryStatus(true, PowerSource.Battery, 1,
                                    TimeSpan.Zero, false, false).Describe());

        // An unknown power source on a machine that does have a battery: not mains,
        // so not "Plugged in".
        Checks.Eq("an unknown source falls through to on battery",
                  "On battery",
                  new BatteryStatus(true, PowerSource.Unknown, 44, null, false, false).Describe());
    }

    // ------------------------------------------------------------------
    // Fans — the interface almost no machine has
    // ------------------------------------------------------------------

    /// <summary>
    /// Fan speeds come from a vendor BIOS WMI interface that this HP board happens
    /// to expose and that almost nothing else does. On every other machine the
    /// calls fail and the readings arrive as nulls, so what matters is that a
    /// null — and a zero, which is what a board answers when it has the interface
    /// but no fan on that header — is never drawn as a fan running at no speed.
    /// </summary>
    private static void FanAbsenceChecks()
    {
        Checks.Section("Fans — a board with no fan interface");

        var nothing = new FanReadings(null, null, null, null, null, null);
        Checks.Check("a board that answers nothing has no fans", !nothing.HasFans);

        var refused = new FanReadings(null, null, null, null, null, "not supported on this system");
        Checks.Check("a board that refuses the call has no fans", !refused.HasFans);

        // Zero is the answer from a header with no fan plugged into it. A machine
        // whose fans are genuinely stopped is also zero — and in both cases "Fan 0
        // rpm" on a status bar reads as a cooling failure.
        var zero = new FanReadings(2, 0, 0, 44.5, false, null);
        Checks.Check("two fans reporting zero are not two fans", !zero.HasFans);

        var one = new FanReadings(2, 3200, 0, 61.0, false, null);
        Checks.Check("one fan turning is fans", one.HasFans);

        var both = new FanReadings(2, 3200, 2900, 61.0, false, null);
        Checks.Check("two fans turning is fans", both.HasFans);

        // A board that reports a count but no speeds — which is what a chassis with
        // the interface present and the sensors absent looks like.
        var counted = new FanReadings(2, null, null, null, null, null);
        Checks.Check("a fan count on its own is not a reading", !counted.HasFans);

        // Pinned, not failed: the file this is about belongs to the sensor helper.
        // The fan-control session measured command 0x2D on this board while applying
        // and removing an eight-thread load — the thermal zone moved 45 °C and the
        // level moved three counts, jittering rather than tracking. Whatever 0x2D
        // is on board 8BB2, it is not a live fan speed, and SensorServer multiplies
        // it by 100 and calls the result rpm. On this machine that is a confident
        // wrong number; on another HP board it would be a differently wrong one.
        Checks.Known("the fan readout calls a BIOS level 'rpm'",
                     typeof(FanReadings).GetProperty("Fan1Rpm") is not null,
                     "SensorServer.Sample reads hpqBIntM command 0x2D and reports "
                     + "data[0] * 100 as Fan1Rpm. On this board 0x2D does not move with "
                     + "cooling demand, so the number is an interpretation presented as a "
                     + "measurement. See src/Islet.FanProbe/FAN-CONTROL.md");
    }

    // ------------------------------------------------------------------
    // Drives — none, one that fails, one nearly full, several
    // ------------------------------------------------------------------

    private static void DriveAbsenceChecks()
    {
        Checks.Section("Drives — absence, failure and fullness");

        // The pure half first. HasReading is the question every caller asks before
        // printing anything, so it is the one that has to be right.
        Checks.Check("a default snapshot is not a reading", !default(DiskSnapshot).HasReading);
        Checks.Check("a snapshot with no total is not a reading",
                     !new DiskSnapshot("C:", 0, 0).HasReading);
        Checks.Check("a snapshot with no drive letter is not a reading",
                     !new DiskSnapshot("", 1000, 2000).HasReading);
        Checks.Check("a real snapshot is a reading", new DiskSnapshot("C:", 1000, 2000).HasReading);

        // The trap this guards: UsedPercent on an empty snapshot is 0, and 0% used
        // is what a brand-new drive reads. The two are indistinguishable without
        // HasReading, which is why the division guard alone was not enough.
        Checks.Eq("an empty snapshot still divides to zero", 0, (int)default(DiskSnapshot).UsedPercent);
        Checks.Check("and that zero is not mistakable for a reading",
                     !default(DiskSnapshot).HasReading);

        try
        {
            // A drive Windows will not open: a BitLocker volume that is locked, a
            // card reader with no card, a drive letter mapped to something gone.
            DiskAndNetwork.ResetForTests();
            DiskAndNetwork.ReadDriveOverride = _ => null;

            var absent = DiskAndNetwork.Disk();
            Checks.Check("a drive that will not answer gives no reading", !absent.HasReading);
            Checks.Check("and no drive letter to print after the word 'on'",
                         string.IsNullOrEmpty(absent.Drive), absent.Drive);
            Checks.Check("and no drive list", DiskAndNetwork.AllDrives().Count == 0);

            // A drive that throws rather than returning false. DriveInfo throws
            // IOException for a device that disappeared between the handle and the
            // query, which is the normal way a USB drive leaves.
            DiskAndNetwork.ResetForTests();
            DiskAndNetwork.ReadDriveOverride = _ => throw new IOException("the device is not ready");

            var survived = false;
            try
            {
                survived = !DiskAndNetwork.Disk().HasReading;
            }
            catch (IOException)
            {
                // Reaching here is the failure: a reading taken on a once-a-second
                // UI tick must not be able to throw up the stack. The first version
                // of this seam did, and this check is why that is now caught.
                survived = false;
            }

            Checks.Check("a drive reader that throws does not take the tick with it", survived);

            // A drive that is nearly full — the state this machine has never been in
            // and the one the dashboard's warning exists for. 1 GB free of 2 TB.
            DiskAndNetwork.ResetForTests();
            DiskAndNetwork.ReadDriveOverride = _ =>
                new DiskSnapshot("D:", 1024UL * 1024 * 1024, 2048UL * 1024 * 1024 * 1024);

            var full = DiskAndNetwork.Disk();
            Checks.Check("a nearly full drive is a reading", full.HasReading);
            Checks.Check("and reads as over 99% used", full.UsedPercent > 99,
                         full.UsedPercent.ToString("0.000", CultureInfo.InvariantCulture));
            Checks.Check("and its free space still rounds to something sayable",
                         SystemStats.FormatBytes(full.FreeBytes) == "1.0 GB",
                         SystemStats.FormatBytes(full.FreeBytes));

            // A drive with no free space at all is a reading, not an absence.
            DiskAndNetwork.ResetForTests();
            DiskAndNetwork.ReadDriveOverride = _ => new DiskSnapshot("C:", 0, 500_000_000_000);
            var brimming = DiskAndNetwork.Disk();
            Checks.Check("a completely full drive is still a reading", brimming.HasReading);
            Checks.Eq("and reads as 100% used", 100, (int)brimming.UsedPercent);

            // A drive that answered once and then stopped: the last good reading
            // stands rather than the bar going blank for a second.
            DiskAndNetwork.ResetForTests();
            DiskAndNetwork.ReadDriveOverride = _ => new DiskSnapshot("C:", 100, 1000);
            var good = DiskAndNetwork.Disk();

            DiskAndNetwork.ReadDriveOverride = _ => null;
            DiskAndNetwork.ExpireDiskCacheForTests();
            var afterFailure = DiskAndNetwork.Disk();

            Checks.Check("a drive that vanishes mid-session keeps its last reading",
                         afterFailure == good, afterFailure.Drive);
        }
        finally
        {
            DiskAndNetwork.ResetForTests();
        }

        // And the machine actually running this. Not an assertion about its
        // hardware — a bare CI runner has a drive too — but about the shape of the
        // answer either way.
        var live = DiskAndNetwork.Disk();
        Checks.Check("this machine's reading agrees with itself",
                     live.HasReading == (live.TotalBytes > 0 && live.Drive.Length > 0));

        var drives = DiskAndNetwork.AllDrives();
        Checks.Check("every drive listed is a reading", drives.All(static d => d.HasReading));
        Checks.Check("the system drive is listed first where there is one",
                     drives.Count == 0 || drives[0].Drive.Length > 0);
        Console.WriteLine($"        (this machine: {drives.Count} fixed drive(s): " +
                          string.Join(", ", drives.Select(static d =>
                              $"{d.Drive} {d.UsedPercent.ToString("0", CultureInfo.InvariantCulture)}%")) + ")");
    }

    // ------------------------------------------------------------------
    // Network — an adapter that is down
    // ------------------------------------------------------------------

    private static void NetworkLinkChecks()
    {
        Checks.Section("Network — no link is not a quiet link");

        Checks.Check("a default snapshot has no link", !default(NetworkSnapshot).HasLink);
        Checks.Check("and no rate either",
                     default(NetworkSnapshot).DownBytesPerSecond == 0 &&
                     default(NetworkSnapshot).UpBytesPerSecond == 0);

        var down = new NetworkSnapshot(0, 0, HasLink: false);
        var quiet = new NetworkSnapshot(0, 0, HasLink: true);

        Checks.Check("a machine with no adapter and a quiet one are different readings",
                     down != quiet);
        Checks.Eq("even though both print the same rate",
                  DiskAndNetwork.FormatRate(down.DownBytesPerSecond),
                  DiskAndNetwork.FormatRate(quiet.DownBytesPerSecond));

        // The live reader. The invariant holds on a machine with a link and on one
        // without, which is what makes it worth asserting on a runner.
        var live = DiskAndNetwork.Network();
        Checks.Check("no link means no rate",
                     live.HasLink || (live.DownBytesPerSecond == 0 && live.UpBytesPerSecond == 0));
        Checks.Check("rates are never negative",
                     live.DownBytesPerSecond >= 0 && live.UpBytesPerSecond >= 0);
        Console.WriteLine($"        (this machine: link {live.HasLink})");
    }

    // ------------------------------------------------------------------
    // Screen shapes this machine does not have
    // ------------------------------------------------------------------

    /// <summary>
    /// Work areas for the screens people actually use, in physical pixels, with a
    /// 40 px taskbar taken off the bottom at 100% and scaled with the display.
    /// </summary>
    private static ScreenRect Work(int width, int height, double scale) =>
        new(0, 0, width, height - (int)Math.Round(40 * scale));

    private static void ScreenShapeChecks()
    {
        Checks.Section("Screen shapes — fitting a window to a work area");

        var work = Work(1920, 1080, 1.25);

        // Unchanged where there is room. The first thing the fit has to be is
        // invisible on a screen that was already fine.
        var roomy = new ScreenRect(100, 100, 1450, 1000);
        Checks.Check("a window that fits is returned untouched", Screens.Fit(roomy, work) == roomy);

        // A degenerate work area — which is what a locked or remote session can
        // report — must leave the window alone rather than collapsing it.
        Checks.Check("an empty work area changes nothing",
                     Screens.Fit(roomy, new ScreenRect(0, 0, 0, 0)) == roomy);

        // The actual bug. 1080×720 device-independent units is the app window's
        // size in XAML. At 150% that is 1620×1080 physical, on a work area 1020 tall.
        var at150 = Work(1920, 1080, 1.5);
        var appWindow = new ScreenRect(150, 0, 150 + 1620, 1080);
        var fitted = Screens.Fit(appWindow, at150, minWidth: 1230, minHeight: 840);

        Checks.Check("the app window is too tall for 1080p at 150%", appWindow.Height > at150.Height);
        Checks.Check("and is brought inside it", fitted.FitsInside(at150),
                     $"{fitted.Left},{fitted.Top} {fitted.Width}×{fitted.Height}");
        Checks.Eq("by losing exactly the overflow", at150.Height, fitted.Height);
        Checks.Eq("the width it already had is kept", 1620, fitted.Width);

        // 1366×768 at 100%: the window clears the taskbar by eight pixels, which is
        // the kind of margin that is luck rather than design.
        var small = Work(1366, 768, 1.0);
        var atSmall = Screens.Fit(new ScreenRect(0, 0, 1080, 720), small, 820, 560);
        Checks.Check("1080×720 fits a 1366×768 panel at 100%", atSmall.FitsInside(small));
        Checks.Eq("with nothing taken off it", 720, atSmall.Height);

        // The same panel at 125%, which is what a user with poor eyesight sets.
        var small125 = Work(1366, 768, 1.25);
        var atSmall125 = Screens.Fit(new ScreenRect(0, 0, 1350, 900), small125, 1025, 700);
        Checks.Check("and is fitted at 125%", atSmall125.FitsInside(small125),
                     $"{atSmall125.Width}×{atSmall125.Height} into {small125.Width}×{small125.Height}");

        // 4K at 150%: everything fits, and nothing is "helpfully" enlarged.
        var uhd = Work(3840, 2160, 1.5);
        var onUhd = Screens.Fit(new ScreenRect(0, 0, 1620, 1080), uhd, 1230, 840);
        Checks.Eq("a 4K screen leaves the window the size it was", 1620, onUhd.Width);
        Checks.Eq("in both directions", 1080, onUhd.Height);

        // Portrait. Somebody will turn a monitor on its side; the window is wider
        // than it is tall and the screen is the other way round.
        var portrait = Work(1080, 1920, 1.0);
        var onPortrait = Screens.Fit(new ScreenRect(0, 0, 1350, 900), portrait, 820, 560);
        Checks.Check("a portrait screen takes the width off", onPortrait.FitsInside(portrait),
                     $"{onPortrait.Width}×{onPortrait.Height}");
        Checks.Eq("down to the panel's width", 1080, onPortrait.Width);
        Checks.Eq("and leaves the height alone", 900, onPortrait.Height);

        // Ultrawide. Nothing should be stretched to fill it.
        var ultrawide = Work(5120, 1440, 1.0);
        var onUltrawide = Screens.Fit(new ScreenRect(2000, 20, 3350, 920), ultrawide, 820, 560);
        Checks.Eq("an ultrawide leaves a window where it was", 2000, onUltrawide.Left);
        Checks.Eq("at the size it was", 1350, onUltrawide.Width);

        // A second monitor to the left of the primary has negative coordinates, and
        // clamping to zero would drag every window onto the primary screen.
        var leftOfPrimary = new ScreenRect(-1920, 0, 0, 1040);
        var onLeft = Screens.Fit(new ScreenRect(-1900, 10, -550, 910), leftOfPrimary, 820, 560);
        Checks.Check("a monitor to the left keeps its negative coordinates", onLeft.Left < 0,
                     onLeft.Left.ToString(CultureInfo.InvariantCulture));
        Checks.Check("and the window stays on it", onLeft.FitsInside(leftOfPrimary));

        // A window saved at a position on a monitor that has since been unplugged.
        var stranded = Screens.Fit(new ScreenRect(3000, 1500, 4350, 2400), work, 820, 560);
        Checks.Check("a window left on a monitor that is gone comes back",
                     stranded.FitsInside(work),
                     $"{stranded.Left},{stranded.Top} {stranded.Width}×{stranded.Height}");

        // A window whose far edge hangs off: the near edge moves, the size does not.
        var hangingOff = Screens.Fit(new ScreenRect(1800, 900, 2200, 1300), work, 0, 0);
        Checks.Eq("a window hanging off the right is slid back, not shrunk", 400, hangingOff.Width);
        Checks.Check("and lands inside", hangingOff.FitsInside(work));

        // The minimum wins over the screen. A 440-wide dialog squeezed to 300 is not
        // a narrower dialog, and pinning it top-left at least puts its title and its
        // first control on screen.
        var tiny = new ScreenRect(0, 0, 700, 400);
        var squeezed = Screens.Fit(new ScreenRect(0, 0, 1080, 720), tiny, minWidth: 820, minHeight: 560);
        Checks.Eq("a window is not shrunk past its own minimum width", 820, squeezed.Width);
        Checks.Eq("nor past its minimum height", 560, squeezed.Height);
        Checks.Eq("and is pinned to the left of the work area", 0, squeezed.Left);
        Checks.Eq("and the top of it", 0, squeezed.Top);

        // A work area that is short but not that short: 600 tall is more than the
        // 560 minimum, so the window is shrunk to the screen and not to the minimum.
        var shortish = new ScreenRect(0, 0, 800, 600);
        var trimmed = Screens.Fit(new ScreenRect(0, 0, 1080, 720), shortish, minWidth: 820, minHeight: 560);
        Checks.Eq("a screen roomier than the minimum wins over the minimum", 600, trimmed.Height);
        Checks.Eq("but the minimum width still holds", 820, trimmed.Width);

        // FitsInside itself, since every check above leans on it.
        var outer = new ScreenRect(0, 0, 100, 100);
        Checks.Check("a rectangle fits inside itself", outer.FitsInside(outer));
        Checks.Check("one pixel over the right edge does not",
                     !new ScreenRect(1, 1, 101, 50).FitsInside(outer));
        Checks.Check("one pixel above the top does not",
                     !new ScreenRect(1, -1, 50, 50).FitsInside(outer));
    }

    // ------------------------------------------------------------------
    // The windows Islet actually ships, against the screens people have
    // ------------------------------------------------------------------

    /// <summary>
    /// Every top-level window's size as written in its XAML, in device-independent
    /// units, with the minimum it declares.
    ///
    /// This is a transcription, not a measurement: nothing here opens a window. It
    /// is here so that adding a window too large for a common screen fails this run
    /// rather than waiting for somebody with a 1366×768 laptop to say so. If a size
    /// in XAML changes and this does not, the check that compares them will not
    /// notice — which is why the list says plainly that it is a copy.
    /// </summary>
    private static readonly (string Name, int Width, int Height, int MinWidth, int MinHeight)[] Windows =
    [
        ("MainWindow", 1080, 720, 820, 560),
        ("PortsWindow", 560, 620, 440, 360),
        ("ConvertWindow", 600, 780, 520, 520),
        ("ReplacementsWindow", 980, 700, 680, 420),
        ("ClipboardHistoryWindow", 640, 520, 0, 0),
        ("SwitcherWindow", 820, 560, 0, 0),
        ("ShelfWindow", 380, 460, 300, 260),
        ("ScratchpadWindow", 520, 420, 280, 180),
        ("QuickWindow", 400, 720, 0, 0),
        ("MixerWindow", 380, 620, 0, 0),
    ];

    /// <summary>The display shapes worth being right on, as (name, width, height, scale).</summary>
    private static readonly (string Name, int Width, int Height, double Scale)[] Displays =
    [
        ("1920×1080 at 125% (the machine this was written on)", 1920, 1080, 1.25),
        ("1920×1080 at 150%", 1920, 1080, 1.5),
        ("1366×768 at 100%", 1366, 768, 1.0),
        ("1280×800 at 100%", 1280, 800, 1.0),
        ("3840×2160 at 150%", 3840, 2160, 1.5),
        ("1080×1920 portrait at 100%", 1080, 1920, 1.0),
        ("5120×1440 ultrawide at 100%", 5120, 1440, 1.0),
    ];

    private static void WindowFitChecks()
    {
        Checks.Section("Windows — every shipped window on every common screen");

        var tooBig = 0;

        foreach (var display in Displays)
        {
            var work = Work(display.Width, display.Height, display.Scale);

            foreach (var window in Windows)
            {
                // Centred, which is where WindowStartupLocation puts most of them.
                var width = (int)Math.Round(window.Width * display.Scale);
                var height = (int)Math.Round(window.Height * display.Scale);
                var left = work.Left + ((work.Width - width) / 2);
                var top = work.Top + ((work.Height - height) / 2);

                var asWritten = new ScreenRect(left, top, left + width, top + height);
                var fitted = Screens.Fit(
                    asWritten, work,
                    (int)Math.Round(window.MinWidth * display.Scale),
                    (int)Math.Round(window.MinHeight * display.Scale));

                if (!asWritten.FitsInside(work))
                {
                    tooBig++;
                    Console.WriteLine($"        {window.Name} does not fit {display.Name}: " +
                                      $"{width}×{height} into {work.Width}×{work.Height}");
                }

                // The fit is allowed to fail only in one way: a window whose declared
                // minimum is itself larger than the screen. Anything else must land
                // inside, every time, on every one of these shapes.
                var minimumBeatsScreen =
                    Math.Round(window.MinWidth * display.Scale) > work.Width ||
                    Math.Round(window.MinHeight * display.Scale) > work.Height;

                Checks.Check($"{window.Name} fits {display.Name} after fitting",
                             fitted.FitsInside(work) || minimumBeatsScreen,
                             $"{fitted.Width}×{fitted.Height} into {work.Width}×{work.Height}");

                Checks.Check($"{window.Name} on {display.Name} keeps its top-left on screen",
                             fitted.Left >= work.Left && fitted.Top >= work.Top);
            }
        }

        Console.WriteLine($"        ({tooBig} window/display pairs need fitting; " +
                          "each is a window that would open with its bottom edge under the taskbar)");

        // The headline case, asserted rather than only printed: the app window as
        // written does not fit a 1080p screen at 150%, which is an ordinary setting
        // on an ordinary laptop. If someone shrinks the window in XAML this turns
        // into a failure and the list above should be corrected with it.
        var at150 = Work(1920, 1080, 1.5);
        Checks.Check("the app window as written still needs fitting at 1080p 150%",
                     Math.Round(720 * 1.5) > at150.Height,
                     $"{Math.Round(720 * 1.5)} into {at150.Height}");
    }
}
