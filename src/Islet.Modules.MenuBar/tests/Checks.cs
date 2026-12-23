// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Islet.Modules.MenuBar;

namespace Islet.Modules.MenuBar.Tests;

/// <summary>
/// Headless checks for the menu bar.
///
/// The bar is mostly a window, and a window is not where the bugs are. The bugs
/// are in the arithmetic nobody looks at twice:
///
///   1. A temperature converted the wrong way, which turns 85 °C into something
///      that reads as comfortable.
///   2. A network rate in the wrong unit, which is wrong by a factor of eight and
///      looks entirely plausible either way.
///   3. A colour band that is off by one at the boundary, so a threshold the user
///      typed can never actually be reached.
///   4. A format that prints something for a sensor that answered nothing — the
///      dash that sits on the bar forever and makes the user think the machine
///      has no fans.
///
/// All four are pure functions over a sample, so all four are checked here with
/// no screen, no sensor and no waiting.
///
/// Run with run-checks.ps1, or `dotnet run --project tests`.
/// Run `dotnet run --project tests -- --probe` to see what this machine answers.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Length > 0 && args[0] == "--probe")
        {
            Probe.Run();
            return 0;
        }

        TemperatureChecks();
        NetworkUnitChecks();
        BandChecks();
        FractionChecks();
        FormatChecks();
        AvailabilityChecks();
        DriveAndDeviceChecks();
        LayoutChecks();
        OptionChecks();
        StripWidthChecks();

        Console.WriteLine();
        Console.WriteLine(_failed == 0
            ? $"All {_passed} checks passed."
            : $"{_passed} passed, {_failed} FAILED.");

        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------
    // 1. Units, both ways
    // ------------------------------------------------------------------

    private static void TemperatureChecks()
    {
        Section("Temperature");

        Close("freezing is 32 °F", Readouts.ToFahrenheit(0), 32);
        Close("boiling is 212 °F", Readouts.ToFahrenheit(100), 212);
        Close("-40 is the same in both", Readouts.ToFahrenheit(-40), -40);
        Close("a hot CPU, 85 °C, is 185 °F", Readouts.ToFahrenheit(85), 185);

        Close("32 °F back to 0 °C", Readouts.ToCelsius(32), 0);
        Close("212 °F back to 100 °C", Readouts.ToCelsius(212), 100);

        // The round trip is the check that catches a conversion written the wrong
        // way round, which still passes a single-direction test at -40.
        foreach (var c in new[] { -40.0, 0, 21.5, 37.0, 68.3, 95, 110 })
        {
            Close($"{c} °C survives the round trip", Readouts.ToCelsius(Readouts.ToFahrenheit(c)), c);
        }

        Eq("Celsius prints with its unit", Readouts.Temperature(61.4, TemperatureUnit.Celsius), "61°C");
        Eq("Fahrenheit prints with its unit", Readouts.Temperature(61.4, TemperatureUnit.Fahrenheit), "143°F");
        Eq("zero degrees is a reading, not a blank",
            Readouts.Temperature(0, TemperatureUnit.Celsius), "0°C");
        Eq("no sensor prints nothing at all",
            Readouts.Temperature(null, TemperatureUnit.Celsius), Readouts.Absent);
        Eq("a NaN from a sensor prints nothing",
            Readouts.Temperature(double.NaN, TemperatureUnit.Celsius), Readouts.Absent);
    }

    private static void NetworkUnitChecks()
    {
        Section("Network units");

        // The whole point of the setting: the same traffic, two numbers that are
        // not each other. A megabyte per second is eight megabits plus the gap
        // between binary and decimal megas.
        const double OneMegabytePerSecond = 1024d * 1024d;

        Close("1 MB/s is 8.389 Mbps",
            Readouts.ToMegabitsPerSecond(OneMegabytePerSecond), 8.388608);
        Close("1 MB/s is 1 MB/s",
            Readouts.ToMegabytesPerSecond(OneMegabytePerSecond), 1);

        Close("megabits convert back to bytes",
            Readouts.MegabitsToBytesPerSecond(Readouts.ToMegabitsPerSecond(OneMegabytePerSecond)),
            OneMegabytePerSecond);
        Close("megabytes convert back to bytes",
            Readouts.MegabytesToBytesPerSecond(Readouts.ToMegabytesPerSecond(OneMegabytePerSecond)),
            OneMegabytePerSecond);

        // A gigabit link, which is the number a user would recognise.
        Close("125 MB/s is a gigabit",
            Readouts.ToMegabitsPerSecond(125 * 1_000_000d / 8 * 8 / 8 * 8) / 8, 125);

        Eq("the unit is always printed, MB/s",
            Readouts.NetworkRate(OneMegabytePerSecond * 2.5, NetworkUnit.MegabytesPerSecond), "2.5 MB/s");
        Eq("the unit is always printed, Mbps",
            Readouts.NetworkRate(1_000_000d / 8 * 20, NetworkUnit.Megabits), "20 Mbps");

        Eq("an idle network is zero, with its unit",
            Readouts.NetworkRate(0, NetworkUnit.MegabytesPerSecond), "0 KB/s");
        Eq("an idle network in megabits is zero too",
            Readouts.NetworkRate(0, NetworkUnit.Megabits), "0 Mbps");

        Eq("no adapter prints nothing",
            Readouts.NetworkRate(null, NetworkUnit.MegabytesPerSecond), Readouts.Absent);
        Eq("a negative rate is not a reading",
            Readouts.NetworkRate(-1, NetworkUnit.MegabytesPerSecond), Readouts.Absent);

        // A 10-gigabit burst, in case somebody plugs the laptop into a lab.
        Eq("a very large rate stays short, MB/s",
            Readouts.NetworkRate(3.0 * 1024 * 1024 * 1024, NetworkUnit.MegabytesPerSecond), "3.0 GB/s");
        Eq("a very large rate stays short, Mbps",
            Readouts.NetworkRate(1.25e9, NetworkUnit.Megabits), "10.0 Gbps");
    }

    // ------------------------------------------------------------------
    // 2. Colour bands, especially at the boundary
    // ------------------------------------------------------------------

    private static void BandChecks()
    {
        Section("Colour bands");

        // Rising: CPU at 60 amber, 85 red.
        Eq("below both is normal", Readouts.BandFor(42, 60, 85, false), Band.Normal);
        Eq("one below medium is still normal", Readouts.BandFor(59.9, 60, 85, false), Band.Normal);
        Eq("exactly on medium is medium", Readouts.BandFor(60, 60, 85, false), Band.Medium);
        Eq("between the two is medium", Readouts.BandFor(70, 60, 85, false), Band.Medium);
        Eq("one below high is still medium", Readouts.BandFor(84.99, 60, 85, false), Band.Medium);
        Eq("exactly on high is high", Readouts.BandFor(85, 60, 85, false), Band.High);
        Eq("above high is high", Readouts.BandFor(100, 60, 85, false), Band.High);

        // Falling: battery amber under 30, red under 15.
        Eq("a full battery is normal", Readouts.BandFor(92, 30, 15, true), Band.Normal);
        Eq("one above medium is normal", Readouts.BandFor(30.1, 30, 15, true), Band.Normal);
        Eq("exactly on medium is medium", Readouts.BandFor(30, 30, 15, true), Band.Medium);
        Eq("between the two is medium", Readouts.BandFor(20, 30, 15, true), Band.Medium);
        Eq("exactly on high is high", Readouts.BandFor(15, 30, 15, true), Band.High);
        Eq("a flat battery is high", Readouts.BandFor(0, 30, 15, true), Band.High);

        // A hand-edited file can put them the wrong way round. The harsher of the
        // two is red either way; the bar must not go blank or throw over it.
        Eq("rising, swapped, still bands sensibly", Readouts.BandFor(90, 85, 60, false), Band.High);
        Eq("rising, swapped, middle is medium", Readouts.BandFor(70, 85, 60, false), Band.Medium);
        Eq("falling, swapped, still bands sensibly", Readouts.BandFor(10, 15, 30, true), Band.High);

        Eq("equal thresholds collapse to two bands", Readouts.BandFor(50, 50, 50, false), Band.High);
        Eq("below equal thresholds is normal", Readouts.BandFor(49, 50, 50, false), Band.Normal);

        Eq("NaN is never alarming", Readouts.BandFor(double.NaN, 60, 85, false), Band.Normal);

        Eq("the three falling readouts are the ones where low is bad",
            string.Join(",", Readouts.Offered.Where(Readouts.LowIsBad)),
            "Battery,BatteryTime,Peripheral");
    }

    private static void FractionChecks()
    {
        Section("Bar fractions");

        Eq("nothing in, nothing out", Readouts.Fraction(null, 100), null);
        Eq("NaN draws no bar", Readouts.Fraction(double.NaN, 100), null);
        Eq("a zero scale draws no bar", Readouts.Fraction(50, 0), null);

        Close("half scale is half a bar", Readouts.Fraction(50, 100) ?? -1, 0.5);
        Close("zero is an empty bar, not an absent one", Readouts.Fraction(0, 100) ?? -1, 0);
        Close("over scale clamps to full", Readouts.Fraction(250, 100) ?? -1, 1);
        Close("below zero clamps to empty", Readouts.Fraction(-5, 100) ?? -1, 0);
    }

    // ------------------------------------------------------------------
    // 3. Formatting: zero, enormous, and nothing at all
    // ------------------------------------------------------------------

    private static void FormatChecks()
    {
        Section("Formatting");

        Eq("zero percent is a reading", Readouts.Percent(0), "0%");
        Eq("a full percent", Readouts.Percent(100), "100%");
        Eq("percentages round, they do not truncate", Readouts.Percent(61.6), "62%");
        Eq("a percentage over 100 is clamped", Readouts.Percent(140), "100%");
        Eq("no percentage prints nothing", Readouts.Percent(null), Readouts.Absent);

        Eq("hours and minutes", Readouts.Duration(TimeSpan.FromMinutes(134)), "2h 14m");
        Eq("under an hour is minutes alone", Readouts.Duration(TimeSpan.FromMinutes(48)), "48m");
        Eq("zero minutes left is a reading", Readouts.Duration(TimeSpan.Zero), "0m");
        Eq("no estimate prints nothing", Readouts.Duration(null), Readouts.Absent);

        // Windows answers with nonsense while the charge settles. Two days of
        // battery is not a reading, it is the firmware shrugging.
        Eq("a three-day estimate is not believed",
            Readouts.Duration(TimeSpan.FromHours(72)), Readouts.Absent);
        Eq("a negative estimate is not believed",
            Readouts.Duration(TimeSpan.FromMinutes(-5)), Readouts.Absent);

        Eq("watts, one decimal while small", Readouts.Watts(12.44), "12.4 W");
        Eq("watts, whole numbers once large", Readouts.Watts(140.6), "141 W");
        Eq("zero watts is a reading", Readouts.Watts(0), "0.0 W");
        Eq("no power reading prints nothing", Readouts.Watts(null), Readouts.Absent);

        Eq("a stopped fan is a reading", Readouts.Rpm(0), "0 rpm");
        Eq("a fast fan", Readouts.Rpm(5400), "5400 rpm");
        Eq("no fan sensor prints nothing", Readouts.Rpm(null), Readouts.Absent);

        Eq("no devices is a reading", Readouts.Count(0), "0");
        Eq("no radio prints nothing", Readouts.Count(null), Readouts.Absent);

        Eq("the memory label says which question is answered",
            Readouts.LabelFor(ReadoutKind.Memory, MemoryBasis.InUse), "RAM");
        Eq("and says so when it is the other one",
            Readouts.LabelFor(ReadoutKind.Memory, MemoryBasis.Committed), "COMMIT");
    }

    // ------------------------------------------------------------------
    // 4. An unavailable readout is left out, not drawn empty
    // ------------------------------------------------------------------

    private static void AvailabilityChecks()
    {
        Section("Availability");

        var options = Everything();

        // A machine with no sensors at all: a desktop with no battery, no fans,
        // no NVIDIA card, no Bluetooth. Only the clock and the date can speak.
        var bare = new MenuBarSample { Now = new DateTime(2026, 3, 9, 14, 5, 0, DateTimeKind.Local) };
        var items = Readouts.Build(bare, options);

        Eq("a machine with no sensors shows only the clock and the date",
            string.Join(",", items.Select(i => i.Kind)), "Date,Clock");

        Check("nothing drawn is ever empty", items.All(i => i.Text.Length > 0));

        // One sensor at a time, to be sure each is excluded on its own account.
        foreach (var kind in Readouts.Offered)
        {
            if (kind is ReadoutKind.Date or ReadoutKind.Clock) continue;

            Check($"{kind} stays off the bar when its sensor says nothing",
                !items.Any(i => i.Kind == kind));
        }

        // And the reverse: a laptop that answers everything shows everything.
        // Split out, so that the three readouts that normally fold into their
        // neighbour are each findable on their own.
        var full = Full();
        options.SplitMetrics = true;
        var all = Readouts.Build(full, options);

        foreach (var kind in Readouts.Offered)
        {
            Check($"{kind} appears once its sensor answers", all.Any(i => i.Kind == kind));
        }

        Check("every item has text", all.All(i => i.Text.Length > 0));

        // A sensor that answers zero is answering. This is the check that stops
        // somebody "fixing" an empty readout by treating 0 as missing.
        var zeroes = full with
        {
            CpuPercent = 0,
            FanRpm = 0,
            NetDownBytesPerSecond = 0,
            NetUpBytesPerSecond = 0,
            BatteryPercent = 0,
            PeripheralPercent = 0,
            DeviceCount = 0,
            UsbCount = 0,
            PowerWatts = 0,
        };

        var zeroItems = Readouts.Build(zeroes, options);

        foreach (var kind in new[]
        {
            ReadoutKind.Cpu, ReadoutKind.Fan, ReadoutKind.Network,
            ReadoutKind.Battery, ReadoutKind.Peripheral, ReadoutKind.Devices,
            ReadoutKind.Usb,
        })
        {
            Check($"{kind} at zero is still on the bar", zeroItems.Any(i => i.Kind == kind));
        }

        // Power is the exception that proves the rule: zero watts comes back from
        // the sampler as null, not zero, because an idle battery is not a
        // measurement of the system's draw. Here it is handed in as a literal 0
        // and must still print rather than vanish.
        Check("a measured zero watts prints", zeroItems.Any(i => i.Kind == ReadoutKind.Power));
    }

    // ------------------------------------------------------------------
    // 4b. Per drive, and the devices attached
    // ------------------------------------------------------------------

    /// <summary>
    /// "Disk 40%" on a machine with an NVMe system drive and a dock is the
    /// wrong question answered confidently, so each drive speaks for itself.
    /// The rule these checks exist to hold is the one the rest of the bar
    /// keeps: a drive that stops answering is not a drive at zero.
    /// </summary>
    private static void DriveAndDeviceChecks()
    {
        Section("Per drive, and devices");

        var options = Everything();
        options.SplitMetrics = true;

        var one = Full();

        // --- One drive: the labels stay the words, not the letter. ---

        var single = Readouts.Build(one, options);
        var disks = single.Where(i => i.Kind == ReadoutKind.Disk).ToList();
        var io = single.Where(i => i.Kind == ReadoutKind.DiskIo).ToList();

        Eq("one drive makes one space item", disks.Count, 1);
        Eq("one drive makes one throughput item", io.Count, 1);
        Eq("with one drive the space label is the word", disks[0].Label, "DISK");
        Eq("with one drive the throughput label is the word", io[0].Label, "I/O");
        Check("space names the free bytes", disks[0].Text.Contains("free", StringComparison.Ordinal));
        Check("throughput separates read from write",
            io[0].Text.StartsWith("R ", StringComparison.Ordinal) &&
            io[0].Text.Contains("W ", StringComparison.Ordinal));

        // --- Two drives: one item each, labelled by letter. ---

        var two = one with
        {
            Drives =
            [
                new DriveSample("C", 72, 190_000_000_000, 680_000_000_000, 12_000_000, 3_000_000),
                new DriveSample("D", 18, 1_600_000_000_000, 2_000_000_000_000, 0, 0),
            ],
        };

        var pair = Readouts.Build(two, options);
        var pairDisks = pair.Where(i => i.Kind == ReadoutKind.Disk).ToList();

        Eq("two drives make two space items", pairDisks.Count, 2);
        Eq("the first is labelled by its letter", pairDisks[0].Label, "C");
        Eq("the second is labelled by its letter", pairDisks[1].Label, "D");
        Check("the two drives do not print the same thing",
            pairDisks[0].Text != pairDisks[1].Text);

        // With labels off, two bare percentages side by side say nothing about
        // which drive is which, so the letter moves into the text.
        options.ShowLabels = false;
        var unlabelled = Readouts.Build(two, options)
            .Where(i => i.Kind == ReadoutKind.Disk).ToList();

        Check("with labels off the letter joins the text",
            unlabelled[0].Text.StartsWith("C ", StringComparison.Ordinal) &&
            unlabelled[1].Text.StartsWith("D ", StringComparison.Ordinal));

        // One drive and no labels: no letter, because there is nothing to tell apart.
        var loneUnlabelled = Readouts.Build(one, options)
            .Single(i => i.Kind == ReadoutKind.Disk);

        Check("with one drive and no labels the letter stays away",
            !loneUnlabelled.Text.StartsWith("C ", StringComparison.Ordinal));

        options.ShowLabels = true;

        // --- A drive that stops answering. ---

        var gone = one with { Drives = [] };
        var goneItems = Readouts.Build(gone, options);

        Check("a drive that stops answering leaves the bar",
            !goneItems.Any(i => i.Kind == ReadoutKind.Disk));
        Check("and takes its throughput with it",
            !goneItems.Any(i => i.Kind == ReadoutKind.DiskIo));
        Check("a drive that stops answering is not a drive at 0%",
            !goneItems.Any(i => i.Text.Contains("0%", StringComparison.Ordinal)));

        // A drive can answer for space and not for throughput: the IOCTL is
        // refused, or this is the first tick and there is no rate yet. The
        // space item stays; the throughput item does not appear at zero.
        var noRate = one with
        {
            Drives = [new DriveSample("C", 72, 190_000_000_000, 680_000_000_000, null, null)],
        };

        var noRateItems = Readouts.Build(noRate, options);

        Check("space still shows when throughput cannot be read",
            noRateItems.Any(i => i.Kind == ReadoutKind.Disk));
        Check("unmeasured throughput is absent, not zero",
            !noRateItems.Any(i => i.Kind == ReadoutKind.DiskIo));
        Eq("an unmeasured rate has no bar to fill",
            Readouts.BusiestOf(noRate.Drives[0]), (double?)null);

        // The reverse: an idle drive measured at zero is a measurement.
        var idle = new DriveSample("C", 72, 190_000_000_000, 680_000_000_000, 0, 0);
        Eq("an idle drive measures zero, which is a reading", Readouts.BusiestOf(idle), (double?)0);

        // And a drive whose space could not be read keeps its throughput.
        var noSpace = one with
        {
            Drives = [new DriveSample("C", null, 0, 0, 12_000_000, 3_000_000)],
        };

        var noSpaceItems = Readouts.Build(noSpace, options);

        Check("unreadable space is absent, not 0%",
            !noSpaceItems.Any(i => i.Kind == ReadoutKind.Disk));
        Check("throughput survives unreadable space",
            noSpaceItems.Any(i => i.Kind == ReadoutKind.DiskIo));

        // --- The band is taken from the busier direction. ---

        Close("the busier direction sets the level",
            Readouts.BusiestOf(new DriveSample("C", 10, 1, 2, 4_194_304, 1_048_576)) ?? -1, 4);
        Close("reading alone still sets it",
            Readouts.BusiestOf(new DriveSample("C", 10, 1, 2, 2_097_152, null)) ?? -1, 2);

        // --- USB, which is the point of the thing: noticing the dock dropped. ---

        var usb = single.Single(i => i.Kind == ReadoutKind.Usb);

        Eq("the USB readout counts the devices", usb.Text, "3");
        Eq("and labels itself", usb.Label, "USB");
        Check("the list sits behind the count",
            usb.Tooltip.Contains("Dock", StringComparison.Ordinal) &&
            usb.Tooltip.Contains("Keyboard", StringComparison.Ordinal));

        // Nothing attached is a fact worth printing. Not having looked is not.
        var noneAttached = one with { UsbCount = 0, UsbNames = [] };
        Check("zero devices attached still prints",
            Readouts.Build(noneAttached, options).Any(i => i.Kind == ReadoutKind.Usb));

        var notAsked = one with { UsbCount = null, UsbNames = [] };
        Check("an unread USB count stays off the bar",
            !Readouts.Build(notAsked, options).Any(i => i.Kind == ReadoutKind.Usb));
    }

    // ------------------------------------------------------------------
    // 5. The shape of the row
    // ------------------------------------------------------------------

    private static void LayoutChecks()
    {
        Section("Layout");

        var options = Everything();
        var full = Full();

        options.SplitMetrics = false;
        var folded = Readouts.Build(full, options);

        Check("CPU and its temperature share an item",
            folded.Single(i => i.Kind == ReadoutKind.Cpu).Text.Contains("°C", StringComparison.Ordinal));
        Check("so the temperature is not also its own item",
            !folded.Any(i => i.Kind == ReadoutKind.CpuTemp));

        options.SplitMetrics = true;
        var split = Readouts.Build(full, options);

        Check("split out, the CPU item is only the load",
            !split.Single(i => i.Kind == ReadoutKind.Cpu).Text.Contains("°C", StringComparison.Ordinal));
        Check("and the temperature gets its own item",
            split.Any(i => i.Kind == ReadoutKind.CpuTemp));

        Check("splitting makes more items than folding", split.Count > folded.Count);

        // Folding needs both halves. With the temperature switched off, the CPU
        // item must not grow a stray separator.
        options.SplitMetrics = false;
        options.For(ReadoutKind.CpuTemp).Enabled = false;
        var oneSided = Readouts.Build(full, options);
        Eq("with the temperature off, CPU is just the load",
            oneSided.Single(i => i.Kind == ReadoutKind.Cpu).Text, "37%");

        // Labels off leaves the numbers alone.
        options = Everything();
        options.ShowLabels = false;
        Check("labels can all be hidden",
            Readouts.Build(full, options).All(i => i.Label.Length == 0));

        // A bar with no scale behind it is never drawn, and the value comes back
        // in its place rather than leaving an item with nothing in it.
        options = Everything();
        options.For(ReadoutKind.Clock).Show = ShowAs.Bar;
        var clock = Readouts.Build(full, options).Single(i => i.Kind == ReadoutKind.Clock);
        Check("the clock has no bar to draw", !clock.ShowBar);
        Check("so it shows its value instead", clock.ShowValue);

        options = Everything();
        options.For(ReadoutKind.Cpu).Show = ShowAs.Bar;
        var cpu = Readouts.Build(full, options).Single(i => i.Kind == ReadoutKind.Cpu);
        Check("a bar-only CPU draws a bar", cpu.ShowBar);
        Check("and does not also print the number", !cpu.ShowValue);

        options.For(ReadoutKind.Cpu).Show = ShowAs.Both;
        cpu = Readouts.Build(full, options).Single(i => i.Kind == ReadoutKind.Cpu);
        Check("both means both", cpu.ShowBar && cpu.ShowValue);

        // The thresholds are in the readout's own unit, so switching to
        // Fahrenheit must not change which band a temperature is in.
        options = Everything();
        var hot = full with { CpuTempC = 86 };

        options.Temperature = TemperatureUnit.Celsius;
        var inC = Readouts.Build(hot, options).Single(i => i.Kind == ReadoutKind.Cpu).Band;

        options.Temperature = TemperatureUnit.Fahrenheit;
        var inF = Readouts.Build(hot, options).Single(i => i.Kind == ReadoutKind.Cpu).Band;

        Eq("the unit does not move the threshold", inC, inF);
    }

    // ------------------------------------------------------------------
    // 6. The options file
    // ------------------------------------------------------------------

    private static void OptionChecks()
    {
        Section("Options");

        Eq("1 second is offered", MenuBarOptions.NearestRate(1), 1);
        Eq("2 seconds is offered", MenuBarOptions.NearestRate(2), 2);
        Eq("5 seconds is offered", MenuBarOptions.NearestRate(5), 5);
        Eq("10 seconds is offered", MenuBarOptions.NearestRate(10), 10);
        Eq("3 rounds to 2", MenuBarOptions.NearestRate(3), 2);
        Eq("7 rounds to 5", MenuBarOptions.NearestRate(7), 5);
        Eq("an absurd rate comes back in range", MenuBarOptions.NearestRate(900), 10);
        Eq("zero comes back in range", MenuBarOptions.NearestRate(0), 1);

        var hand = new MenuBarOptions
        {
            UpdateSeconds = 37,
            Spacing = 9000,
            BarWidth = -4,
            NetworkFullScale = 0,
        };

        hand.Readouts["NotAReadout"] = new ReadoutSettings();
        hand.Readouts[nameof(ReadoutKind.Cpu)] = new ReadoutSettings
        {
            Enabled = true,
            Medium = double.NaN,
            High = double.NaN,
            Show = (ShowAs)99,
        };

        hand.Sanitise();

        Eq("a hand-edited rate is pulled back", hand.UpdateSeconds, 10);
        Check("spacing is clamped", hand.Spacing <= 48);
        Check("bar width is clamped", hand.BarWidth >= 10);
        Check("the network scale cannot be zero", hand.NetworkFullScale > 0);
        Check("an unknown readout is dropped", !hand.Readouts.ContainsKey("NotAReadout"));
        Check("a nonsense display mode falls back", hand.For(ReadoutKind.Cpu).Show == ShowAs.Value);
        Check("NaN thresholds fall back to the defaults",
            !double.IsNaN(hand.For(ReadoutKind.Cpu).Medium));
        Check("and the user's switch is left alone", hand.For(ReadoutKind.Cpu).Enabled);

        Check("the game-mode badge is not a readout the user can switch on",
            !Readouts.Offered.Contains(ReadoutKind.Game));
        Check("and it is never built from a sample",
            !Readouts.Build(Full(), Everything()).Any(i => i.Kind == ReadoutKind.Game));

        Check("every readout has a default", Readouts.Offered
            .All(k => MenuBarOptions.Default(k) is not null));

        // The shipped set is small on purpose.
        var shipped = Readouts.Offered.Where(k => MenuBarOptions.Default(k).Enabled).ToList();
        Eq("the default bar is four things",
            string.Join(",", shipped), "Cpu,Memory,Battery,Clock");

        // Migration: an existing user's switches come across.
        var shared = new Islet.Core.Settings
        {
            MenuBarShowCpu = false,
            MenuBarShowMemory = true,
            MenuBarShowNetwork = true,
            MenuBarShowFans = true,
            MenuBarShowBattery = false,
            MenuBarUpdateSeconds = 3,
            MenuBarUse24Hour = false,
        };

        var migrated = new MenuBarOptions();
        migrated.MigrateFrom(shared);
        migrated.Sanitise();

        Check("a readout the user had off stays off", !migrated.For(ReadoutKind.Cpu).Enabled);
        Check("a readout the user had on stays on", migrated.For(ReadoutKind.Network).Enabled);
        Check("the battery the user hid stays hidden", !migrated.For(ReadoutKind.Battery).Enabled);
        Check("the old fans-and-temperature switch becomes both",
            migrated.For(ReadoutKind.Fan).Enabled && migrated.For(ReadoutKind.CpuTemp).Enabled);
        Eq("the old update rate lands on the nearest offered one", migrated.UpdateSeconds, 2);
        Check("the clock format comes across", !migrated.Use24Hour);
        Check("migration happens once", migrated.Migrated);

        // Readouts that did not exist before are off, not on.
        foreach (var kind in new[]
        {
            ReadoutKind.BatteryTemp, ReadoutKind.Peripheral, ReadoutKind.Devices, ReadoutKind.Power,
        })
        {
            Check($"{kind} is not switched on behind the user's back",
                !migrated.For(kind).Enabled);
        }
    }

    // ------------------------------------------------------------------
    // Fixtures
    // ------------------------------------------------------------------
    // Does it fit? — measured, on screens this machine does not have
    // ------------------------------------------------------------------

    /// <summary>
    /// How wide the row of readouts actually wants to be.
    ///
    /// A real WPF measure pass over the real <see cref="ReadoutStrip"/>, not an
    /// estimate: the strip is built from TextBlocks at the shipped caption size
    /// and the widths that matter are the ones Segoe produces. Nothing is shown —
    /// a StackPanel measured against infinity needs no window and no appbar, which
    /// also means this is safe to run while Islet is live and while other people
    /// are using the desktop.
    ///
    /// The bar sizes itself to the monitor, so the question is never "is the window
    /// wide enough"; it is whether the readouts fit inside it. The window's Grid is
    /// Auto / star / Auto with the readouts in the third column, so when they do not
    /// fit, the star column collapses to nothing and the readouts run off the right
    /// edge — taking the clock, which is last and is the one thing on the bar people
    /// look at without meaning to.
    /// </summary>
    private static double StripWidth(MenuBarOptions options, MenuBarSample sample)
    {
        var host = new StackPanel { Orientation = Orientation.Horizontal };
        var resources = new Border();

        new ReadoutStrip(host, resources).Update(Readouts.Build(sample, options), options);

        host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return host.DesiredSize.Width;
    }

    private static void StripWidthChecks()
    {
        Section("Fitting a narrow screen");

        // The logo, the window's 12 px margins and a little air between the name on
        // the left and the readouts on the right. Measured off MenuBarWindow.xaml:
        // an 18 px mark, an 8 px gap, "Islet" at caption size, 12 px either side.
        const double Furniture = 90;

        var full = Full();

        var everything = StripWidth(Everything(), full);
        var shipped = StripWidth(Shipped(), full);

        Console.WriteLine($"        every readout on: {everything:0} DIU; " +
                          $"the shipped set: {shipped:0} DIU (plus about {Furniture} of furniture)");

        // The screens worth being right on, as width in device-independent units —
        // which is what the strip is measured in. A 1366×768 panel at 100% gives
        // 1366; the same panel at 125% gives 1093, and that is the narrow case.
        (string Name, double Diu)[] screens =
        [
            ("1920×1080 at 125% (the machine this was written on)", 1920 / 1.25),
            ("1920×1080 at 150%", 1920 / 1.5),
            ("1366×768 at 100%", 1366),
            ("1366×768 at 125%", 1366 / 1.25),
            ("1280×800 at 100%", 1280),
            ("1080×1920 portrait at 100%", 1080),
        ];

        foreach (var screen in screens)
        {
            Check($"the shipped set of readouts fits {screen.Name}",
                  shipped + Furniture <= screen.Diu);

            if (everything + Furniture > screen.Diu)
            {
                Console.WriteLine($"        with every readout on, {screen.Name} is " +
                                  $"{everything + Furniture - screen.Diu:0} DIU short");
            }
        }

        // Switching every readout on is a thing a person can do from the settings
        // page, and then the bar has to choose. It drops from the left, so the clock
        // is the last thing to go and never does.
        foreach (var screen in screens)
        {
            var host = new StackPanel { Orientation = Orientation.Horizontal };
            var strip = new ReadoutStrip(host, new Border());
            var items = Readouts.Build(full, Everything());
            strip.Update(items, Everything());

            var room = screen.Diu - Furniture;
            var dropped = strip.Fit(room);

            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Check($"with everything on, what is left fits {screen.Name}", host.DesiredSize.Width <= room + 0.5);
            Check("  and something was dropped only if it had to be", dropped > 0 == everything > room);
            Check("  and the last readout, the clock, is still there",
                  items[^1].Kind == ReadoutKind.Clock && host.Children[^1].Visibility == Visibility.Visible);

            // Moved to a wider screen, everything comes back.
            Check("  and all of it returns when there is room", strip.Fit(5000) == 0);
        }

        Check("the shipped set is narrower than every readout at once", shipped < everything);
        Check("and the shipped set is not itself enormous", shipped < 700);
    }

    /// <summary>The readouts a fresh install actually turns on.</summary>
    private static MenuBarOptions Shipped()
    {
        var options = new MenuBarOptions { Migrated = true };
        options.Sanitise();
        return options;
    }

    // ------------------------------------------------------------------

    /// <summary>Every readout switched on, so nothing is excluded by a setting.</summary>
    private static MenuBarOptions Everything()
    {
        var options = new MenuBarOptions { Migrated = true };
        options.Sanitise();

        foreach (var kind in Readouts.Offered) options.For(kind).Enabled = true;

        return options;
    }

    /// <summary>A laptop where every sensor happens to answer.</summary>
    private static MenuBarSample Full() => new()
    {
        Now = new DateTime(2026, 3, 9, 14, 5, 0, DateTimeKind.Local),
        CpuPercent = 37,
        CpuTempC = 58,
        GpuPercent = 12,
        GpuTempC = 44,
        MemoryInUsePercent = 61,
        MemoryInUseBytes = 5_200_000_000,
        MemoryCommittedPercent = 48,
        MemoryCommittedBytes = 7_400_000_000,
        Drives = [new DriveSample("C", 72, 190_000_000_000, 680_000_000_000, 12_000_000, 3_000_000)],
        UsbCount = 3,
        UsbNames = ["Keyboard", "Dock", "Webcam"],
        NetDownBytesPerSecond = 2_400_000,
        NetUpBytesPerSecond = 180_000,
        FanRpm = 2600,
        PowerWatts = 18.4,
        BatteryPercent = 82,
        BatteryTime = TimeSpan.FromMinutes(146),
        BatteryTempC = 31,
        PeripheralPercent = 64,
        PeripheralName = "Mouse",
        DeviceCount = 2,
    };

    // ------------------------------------------------------------------
    // Plumbing
    // ------------------------------------------------------------------

    private static void Section(string name)
    {
        Console.WriteLine();
        Console.WriteLine("— " + name);
    }

    private static void Check(string what, bool passed)
    {
        if (passed)
        {
            _passed++;
            Console.WriteLine("  ok    " + what);
            return;
        }

        _failed++;
        Console.WriteLine("  FAIL  " + what);
    }

    private static void Eq<T>(string what, T actual, T expected)
    {
        if (Equals(actual, expected))
        {
            Check(what, true);
            return;
        }

        Check($"{what}  (expected {Show(expected)}, got {Show(actual)})", false);
    }

    private static void Close(string what, double actual, double expected)
    {
        if (Math.Abs(actual - expected) < 1e-6)
        {
            Check(what, true);
            return;
        }

        Check($"{what}  (expected {expected.ToString(CultureInfo.InvariantCulture)}, " +
              $"got {actual.ToString(CultureInfo.InvariantCulture)})", false);
    }

    private static string Show<T>(T value) =>
        value is null ? "null" :
        value is string s ? "\"" + s + "\"" :
        Convert.ToString(value, CultureInfo.InvariantCulture) ?? "?";
}
