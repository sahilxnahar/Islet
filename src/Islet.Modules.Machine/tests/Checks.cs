// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Islet.Core;

namespace Islet.Modules.Machine.Tests;

/// <summary>
/// Headless checks for the capability service and the wording of the page it feeds.
///
/// Same shape as tests\Checks.cs in Islet.Core: a console program, no framework, no
/// packages. Nothing here probes hardware, opens a window, writes to %APPDATA% or
/// goes near the network — every machine it asks about is written out by hand.
///
/// That is the whole point. There is one computer to develop on and it answers one
/// set of questions: it has a battery, one display, a discrete GPU, a Bluetooth
/// radio with a phone on it and a board whose fan readings do not track temperature.
/// Every other case — the desktop with no battery, the dock with three monitors, the
/// board with no fan interface, the Ryzen laptop with no NVIDIA tool, the monitor
/// that will not give up a brightness range, a machine where nobody registered the
/// module probes at all — can only be reached by handing the pure functions a
/// <see cref="MachineCapabilities"/> somebody wrote. So that is what happens here.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        FirmwareStringChecks();
        GpuClassificationChecks();
        ChassisChecks();
        FanReportChecks();
        CombineChecks();
        MachineChecks();
        AbsenceWordingChecks();
        WordingChecks();

        Console.WriteLine();
        if (_failed == 0)
        {
            Console.WriteLine($"All {_passed} checks passed.");
            return 0;
        }

        Console.WriteLine($"{_passed} passed, {_failed} FAILED.");
        return 1;
    }

    // ------------------------------------------------------------------

    private static void FirmwareStringChecks()
    {
        Section("Strings a vendor typed into SMBIOS");

        // The placeholders are the point. A large number of desktop boards ship
        // with these in the fields that are supposed to name the machine, and
        // printing them verbatim is how a page ends up saying the model is
        // "To Be Filled By O.E.M.".
        Eq("a real value survives", "HP", FirmwareIdentity.Clean("HP"));
        Eq("whitespace is trimmed", "HP", FirmwareIdentity.Clean("  HP  "));
        Eq("empty is nothing", null, FirmwareIdentity.Clean(""));
        Eq("null is nothing", null, FirmwareIdentity.Clean(null));
        Eq("whitespace is nothing", null, FirmwareIdentity.Clean("   "));
        Eq("O.E.M. placeholder", null, FirmwareIdentity.Clean("To Be Filled By O.E.M."));
        Eq("placeholder, other case", null, FirmwareIdentity.Clean("to be filled by o.e.m."));
        Eq("Default string", null, FirmwareIdentity.Clean("Default string"));
        Eq("System Product Name", null, FirmwareIdentity.Clean("System Product Name"));
        Eq("the word unknown", null, FirmwareIdentity.Clean("Unknown"));
        Eq("a model that merely contains a placeholder word is kept",
            "OEM Workstation 400", FirmwareIdentity.Clean("OEM Workstation 400"));

        Section("Naming the machine without saying the maker twice");

        // The real values from the development machine. The naive version of this
        // prints "HP HP Victus by HP Gaming Laptop", which is the sort of thing
        // that makes a page look like nobody read it.
        Eq("the maker is not repeated",
            "Victus by HP Gaming Laptop 15-fa1xxx",
            FirmwareIdentity.DescribeModel("HP", "Victus by HP Gaming Laptop 15-fa1xxx"));
        Eq("a maker that is absent from the model is put in front",
            "Dell Inc. Latitude 5420",
            FirmwareIdentity.DescribeModel("Dell Inc.", "Latitude 5420"));
        Eq("the match ignores case",
            "lenovo ThinkPad X1",
            FirmwareIdentity.DescribeModel("Lenovo", "lenovo ThinkPad X1"));
        Eq("no maker", "Latitude 5420", FirmwareIdentity.DescribeModel(null, "Latitude 5420"));
        Eq("no model", "Dell Inc.", FirmwareIdentity.DescribeModel("Dell Inc.", null));
        Eq("neither", "Unnamed machine", FirmwareIdentity.DescribeModel(null, null));
        Eq("both placeholders", "Unnamed machine",
            FirmwareIdentity.DescribeModel("To Be Filled By O.E.M.", "To Be Filled By O.E.M."));

        Section("The board and firmware lines");

        var real = new FirmwareIdentity(
            "HP", "Victus by HP Gaming Laptop 15-fa1xxx", "103C_5335M7 HP Victus",
            "HP", "8BB2", "63.43", "AMI", "F.23", "03/30/2026");

        Eq("the real board line", "8BB2 (HP), version 63.43", real.BoardLine);
        Eq("the real firmware line", "F.23 (AMI), 03/30/2026", real.BiosLine);

        var bare = new FirmwareIdentity("HP", "X", null, null, "8BB2", null, null, null, null);
        Eq("a board with no maker or version", "8BB2", bare.BoardLine);

        var empty = new FirmwareIdentity("HP", "X", null, "HP", null, "1.0", null, null, null);
        Eq("no board at all", "Not reported", empty.BoardLine);
        Eq("no firmware at all", "Not reported", empty.BiosLine);

        var sameName = new FirmwareIdentity(null, null, null, "ASUSTeK", "ASUSTeK PRIME B550", "1.0", null, null, null);
        Eq("a board that already names its maker", "ASUSTeK PRIME B550, version 1.0", sameName.BoardLine);

        var placeholderBoard = new FirmwareIdentity(
            null, null, null, "To Be Filled By O.E.M.", "To Be Filled By O.E.M.", null, null, null, null);
        Eq("a board filled in by nobody", "Not reported", placeholderBoard.BoardLine);
    }

    // ------------------------------------------------------------------

    private static void GpuClassificationChecks()
    {
        Section("Integrated or a graphics card, from the adapter's own name");

        // The two on this machine, which is the only pair ever observed.
        Eq("the RTX 2050", GpuClass.Discrete, Classify("NVIDIA GeForce RTX 2050", "NVIDIA"));
        Eq("the Intel iGPU", GpuClass.Integrated, Classify("Intel(R) UHD Graphics", "Intel Corporation"));

        // The awkward ones, and the reason the discrete markers are checked first.
        // On a Ryzen laptop the integrated GPU is called "AMD Radeon(TM) Graphics"
        // and a card is called "AMD Radeon RX 7600"; both contain "Radeon".
        Eq("an AMD APU", GpuClass.Integrated, Classify("AMD Radeon(TM) Graphics", "Advanced Micro Devices, Inc."));
        Eq("an AMD card", GpuClass.Discrete, Classify("AMD Radeon RX 7600", "Advanced Micro Devices, Inc."));
        Eq("an AMD workstation card", GpuClass.Discrete, Classify("AMD Radeon Pro W5500", null));
        Eq("an older APU", GpuClass.Integrated, Classify("AMD Radeon Vega 8 Graphics", null));

        // The name that makes the order load-bearing rather than tidy: a real card
        // whose name contains an integrated marker as well as a discrete one.
        // Checked after the two above so that swapping the loops shows up here and
        // nowhere else.
        Eq("a card named after an integrated family",
            GpuClass.Discrete, Classify("AMD Radeon RX Vega 64", "Advanced Micro Devices, Inc."));

        // Same trap on Intel since Meteor Lake: Arc is now both.
        Eq("Arc on the processor", GpuClass.Integrated, Classify("Intel(R) Arc(TM) Graphics", "Intel Corporation"));
        Eq("an Arc card", GpuClass.Discrete, Classify("Intel(R) Arc(TM) A770 Graphics", "Intel Corporation"));
        Eq("a newer Arc card", GpuClass.Discrete, Classify("Intel(R) Arc(TM) B580 Graphics", "Intel Corporation"));

        Eq("a Quadro", GpuClass.Discrete, Classify("NVIDIA Quadro P1000", "NVIDIA"));
        Eq("an older Intel iGPU", GpuClass.Integrated, Classify("Intel(R) HD Graphics 620", "Intel Corporation"));
        Eq("an Iris iGPU", GpuClass.Integrated, Classify("Intel(R) Iris(R) Xe Graphics", "Intel Corporation"));
        Eq("an ARM laptop", GpuClass.Integrated, Classify("Qualcomm(R) Adreno(TM) X1-85 GPU", "Qualcomm"));

        // A software adapter is neither, and calling one a graphics card is how a
        // remote session grows hardware it does not have.
        Eq("the fallback driver", GpuClass.Unknown, Classify("Microsoft Basic Display Adapter", "Microsoft"));
        Eq("a remote session", GpuClass.Unknown, Classify("Microsoft Remote Display Adapter", "Microsoft"));
        Eq("a virtual machine", GpuClass.Unknown, Classify("VMware SVGA 3D", "VMware, Inc."));
        Eq("a virtual display driver", GpuClass.Unknown, Classify("Parsec Virtual Display Adapter", "Parsec"));

        // Vendor as the last word, for a card whose model name is not recognised.
        Eq("an unknown NVIDIA part", GpuClass.Discrete, Classify("NVIDIA Something New", "NVIDIA"));
        Eq("an unknown part from the provider alone", GpuClass.Discrete, Classify("GB207 Graphics Device", "NVIDIA"));

        Eq("nothing at all", GpuClass.Unknown, Classify(null, null));
        Eq("an empty name", GpuClass.Unknown, Classify("   ", "Intel Corporation"));
        Eq("an unrecognised vendor stays unknown", GpuClass.Unknown, Classify("Some Other Graphics", "Someone"));
    }

    private static GpuClass Classify(string? name, string? provider) =>
        MachineQuestions.ClassifyAdapter(name, provider);

    // ------------------------------------------------------------------

    private static void ChassisChecks()
    {
        Section("Laptop or desktop, from the lid and the battery bay");

        // The one this machine produces.
        var laptop = ChassisFacts.From(lid: true, batteryBay: true);
        Eq("a lid and a bay is a laptop", ChassisKind.Laptop, laptop.Kind);
        Check("and it says why", laptop.Evidence.Contains("lid", StringComparison.Ordinal));

        // The ones it cannot. A tower reports neither; a server or an all-in-one
        // with a UPS-backed bay reports a bay and no lid; a laptop with the lid
        // switch missing from firmware still has a bay.
        Eq("neither is a desktop", ChassisKind.Desktop, ChassisFacts.From(false, false).Kind);
        Eq("a bay with no lid is still a laptop", ChassisKind.Laptop, ChassisFacts.From(false, true).Kind);
        Eq("a lid with no bay is a laptop", ChassisKind.Laptop, ChassisFacts.From(true, false).Kind);

        // The call failing is not the same answer as "desktop", and this is the
        // guard that keeps those apart.
        Eq("no answer at all is unknown", ChassisKind.Unknown, ChassisFacts.From(null, null).Kind);
        Eq("the shared unknown", ChassisKind.Unknown, ChassisFacts.Unknown.Kind);

        Check("a bay with no lid says so",
            ChassisFacts.From(false, true).Evidence.Contains("battery bay", StringComparison.Ordinal));
        Check("a desktop says what it did not find",
            ChassisFacts.From(false, false).Evidence.Contains("neither", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The real report this machine's elevated probe left behind, trimmed to the
    /// lines the parser cares about and the shape around them. Transcribed from
    /// %APPDATA%\Islet\fan-probe.txt on 22 December 2026.
    /// </summary>
    private const string RealReport = """
        Islet fan probe
        ===============
        Run at 2026-12-19 04:21:59
        Elevated: True

        This probe sends READ commands only. Writes are unrepresentable in the code.

        Machine
        -------
          Manufacturer         HP
          Product              8BB2

        HP BIOS numeric sensors (fans live here)
        ----------------------------------------
          the class exists but has no instances on this board

        HP BIOS state sensors
        ---------------------
          none
        """;

    private static void FanReportChecks()
    {
        Section("Reading the elevated probe's report");

        var real = FanReportSummary.Parse(RealReport);
        Eq("when it ran", new DateTime(2026, 12, 19, 4, 21, 59), real.RunAt);
        Eq("it had administrator", true, real.Elevated);
        Eq("the vendor's fan sensor class was empty", false, real.VendorFanSensors);
        Check("and the page gets a sentence about it",
            real.Describe().Contains("19 December 2026", StringComparison.Ordinal));
        Check("which says the class was empty",
            real.Describe().Contains("present but empty", StringComparison.Ordinal));

        // A board that does have the sensors — which is what this parser exists to
        // be able to tell apart, and which this machine cannot produce.
        var withSensors = RealReport.Replace(
            "  the class exists but has no instances on this board",
            "  Fan 1                                      2300 rpm",
            StringComparison.Ordinal);
        Eq("a board with real sensors", true, FanReportSummary.Parse(withSensors).VendorFanSensors);
        Check("and the sentence changes",
            FanReportSummary.Parse(withSensors).Describe().Contains("found instances", StringComparison.Ordinal));

        var none = RealReport.Replace(
            "  the class exists but has no instances on this board", "  none", StringComparison.Ordinal);
        Eq("the word none is also empty", false, FanReportSummary.Parse(none).VendorFanSensors);

        // Tolerance. This is a human-readable report written by a different
        // executable, so every line it wants may be missing or reworded, and a
        // missing line must be null rather than a false.
        Eq("nothing at all", FanReportSummary.Nothing, FanReportSummary.Parse(null));
        Eq("an empty report", FanReportSummary.Nothing, FanReportSummary.Parse("   "));
        Eq("a report with no run line", null, FanReportSummary.Parse("Elevated: True").RunAt);
        Eq("a report with no elevated line", null, FanReportSummary.Parse("Run at 2026-12-19 04:21:59").Elevated);
        Eq("a run line that is not a date", null, FanReportSummary.Parse("Run at never").RunAt);
        Eq("an elevated line that is not a bool", null, FanReportSummary.Parse("Elevated: perhaps").Elevated);
        Eq("no sensor section", null, FanReportSummary.Parse("Run at 2026-12-19 04:21:59").VendorFanSensors);
        Eq("nothing to describe", "", FanReportSummary.Nothing.Describe());

        // Windows line endings, because the file on disk has them.
        var crlf = RealReport.Replace("\n", "\r\n", StringComparison.Ordinal);
        Eq("the file as it is actually written", false, FanReportSummary.Parse(crlf).VendorFanSensors);
        Eq("and the date survives it", new DateTime(2026, 12, 19, 4, 21, 59), FanReportSummary.Parse(crlf).RunAt);
    }

    // ------------------------------------------------------------------

    private static void CombineChecks()
    {
        Section("A feature that rests on several answers takes the worst");

        var present = Finding.Yes("p", "yes");
        var absent = Finding.No("p", "no");
        var elevate = Finding.Elevate("p", "ask");
        var shaky = Finding.Shaky("p", "lies");
        var unsure = Finding.Unsure("p", "nobody asked");

        Eq("nothing needed works everywhere", Support.Present, MachineQuestions.Combine([]).Level);
        Eq("all present", Support.Present, MachineQuestions.Combine([present, present]).Level);
        Eq("one missing is missing", Support.Absent, MachineQuestions.Combine([present, absent]).Level);
        Eq("missing beats everything", Support.Absent, MachineQuestions.Combine([shaky, elevate, absent]).Level);

        // Unreliable above NeedsAdministrator on purpose: a prompt is something the
        // user can act on, a number that lies is not.
        Eq("unreliable beats a prompt", Support.Unreliable, MachineQuestions.Combine([elevate, shaky]).Level);
        Eq("a prompt beats not knowing", Support.NeedsAdministrator, MachineQuestions.Combine([unsure, elevate]).Level);
        Eq("not knowing beats working", Support.Unknown, MachineQuestions.Combine([present, unsure]).Level);

        Check("the reason comes with it",
            MachineQuestions.Combine([present, absent]).Detail == "no");
    }

    // ------------------------------------------------------------------

    private static void MachineChecks()
    {
        Section("A desktop PC, which has never run this");

        var desktop = Desktop();
        Eq("no battery", Support.Absent, Ask(desktop, MachineQuestion.Battery));
        Eq("two monitors is a real choice", Support.Present, Ask(desktop, MachineQuestion.SecondDisplay));
        Eq("neither monitor gives up a backlight", Support.Absent, Ask(desktop, MachineQuestion.AdjustableBrightness));
        Eq("an AMD card is still a card", Support.Present, Ask(desktop, MachineQuestion.DiscreteGpu));
        Eq("but Islet cannot read its temperature", Support.Absent, Ask(desktop, MachineQuestion.GpuTemperature));
        Eq("no Bluetooth radio", Support.Absent, Ask(desktop, MachineQuestion.BluetoothRadio));
        Eq("so nothing paired", Support.Absent, Ask(desktop, MachineQuestion.BluetoothAudio));
        Check("and the battery line does not offer a bay",
            !desktop.Answer(MachineQuestion.Battery).Detail.Contains("bay", StringComparison.Ordinal));

        Section("A laptop in a dock with its battery taken out");

        var docked = Docked();
        Eq("still no battery", Support.Absent, Ask(docked, MachineQuestion.Battery));
        Check("but the bay is mentioned, which is a different sentence",
            docked.Answer(MachineQuestion.Battery).Detail.Contains("bay", StringComparison.Ordinal));
        Eq("three monitors", Support.Present, Ask(docked, MachineQuestion.SecondDisplay));
        Eq("one of which is adjustable", Support.Present, Ask(docked, MachineQuestion.AdjustableBrightness));
        Check("and it says how many",
            docked.Answer(MachineQuestion.AdjustableBrightness).Detail.Contains("1 of 3", StringComparison.Ordinal));

        Section("A board with no fan interface at all, which is almost every board");

        var noFans = NoFanBoard();
        Eq("the helper is up and says there are none", Support.Absent, Ask(noFans, MachineQuestion.FanReadings));
        Check("in those words",
            noFans.Answer(MachineQuestion.FanReadings).Detail.Contains("no fans", StringComparison.Ordinal));
        Eq("and setting one is still not offered", Support.Absent, Ask(noFans, MachineQuestion.FanControl));
        Check("for a reason that is about Islet, not about the board",
            noFans.Answer(MachineQuestion.FanControl).Detail.Contains("any machine", StringComparison.Ordinal));

        Section("This machine's own board, measured and found wanting");

        var here = ThisBoard();
        Eq("the fan reading answers and cannot be believed",
            Support.Unreliable, Ask(here, MachineQuestion.FanReadings));
        Check("and it names the measurement",
            here.Answer(MachineQuestion.FanReadings).Detail.Contains("45", StringComparison.Ordinal));

        // The important half: it is a property of the board, not of whether the
        // helper happens to be running. Asking again with no helper must not turn
        // a known-bad reading into a hopeful "needs administrator".
        var hereNoHelper = here with { FanHelperRunning = false, Fans = null };
        Eq("and it stays that way with the helper down",
            Support.Unreliable, Ask(hereNoHelper, MachineQuestion.FanReadings));

        Eq("the same board on a machine with no report is still unreliable",
            Support.Unreliable, Ask(here with { FanReport = null }, MachineQuestion.FanReadings));

        Section("A board nobody has measured");

        var unmeasured = NoFanBoard() with
        {
            FanHelperRunning = false,
            Fans = null,
            FanReport = null,
        };
        Eq("gets the benefit of the doubt and a prompt",
            Support.NeedsAdministrator, Ask(unmeasured, MachineQuestion.FanReadings));
        Check("and is told the prompt may come back with nothing",
            unmeasured.Answer(MachineQuestion.FanReadings).Detail
                .Contains("no fan interface at all", StringComparison.Ordinal));

        Section("Windows 10, where half the window chrome does not exist");

        var win10 = Desktop() with { WindowsBuild = WindowsVersion.Win10V22H2 };
        Eq("no rounded corners", Support.Absent, Ask(win10, MachineQuestion.RoundedCorners));
        Eq("no Mica", Support.Absent, Ask(win10, MachineQuestion.MicaBackdrop));

        var early11 = Desktop() with { WindowsBuild = WindowsVersion.Win11 };
        Eq("21H2 rounds corners", Support.Present, Ask(early11, MachineQuestion.RoundedCorners));
        Eq("but has no reliable Mica", Support.Absent, Ask(early11, MachineQuestion.MicaBackdrop));

        Eq("the feature needs both, so 21H2 does not get it",
            Support.Absent,
            MachineQuestions.Verdicts(early11).Single(v => v.Name.Contains("Mica", StringComparison.Ordinal)).Finding.Level);

        Section("Nobody registered the module probes");

        // The regression this exists to stop. An unasked question must never be
        // drawn as a no: a feature that vanishes because nothing was registered is
        // a feature that vanished for no reason, and nobody could ever find out why.
        var bare = Desktop() with { Bluetooth = null, Brightness = null };
        Eq("Bluetooth is not known", Support.Unknown, Ask(bare, MachineQuestion.BluetoothRadio));
        Eq("nor is what is paired", Support.Unknown, Ask(bare, MachineQuestion.BluetoothAudio));
        Eq("nor brightness", Support.Unknown, Ask(bare, MachineQuestion.AdjustableBrightness));

        foreach (var question in new[]
                 {
                     MachineQuestion.BluetoothRadio, MachineQuestion.BluetoothAudio,
                     MachineQuestion.AdjustableBrightness,
                 })
        {
            Check($"{question} says who did not answer",
                bare.Answer(question).Probe.Contains("not loaded", StringComparison.Ordinal));
        }

        Check("and no verdict calls an unasked question a no",
            MachineQuestions.Verdicts(bare)
                .Where(v => v.Needs.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)
                            || v.Needs.Contains("backlight", StringComparison.OrdinalIgnoreCase))
                .All(v => v.Finding.Level == Support.Unknown));

        Section("Every question has an answer");

        foreach (var question in Enum.GetValues<MachineQuestion>())
        {
            var finding = desktop.Answer(question);
            Check($"{question} names its probe", finding.Probe.Length > 0);
            Check($"{question} gives a reason", finding.Detail.Length > 8);
        }

        Eq("and the dictionary holds all of them",
            Enum.GetValues<MachineQuestion>().Length, desktop.Answers.Count);
    }

    private static Support Ask(MachineCapabilities facts, MachineQuestion question) =>
        facts.Answer(question).Level;

    // ------------------------------------------------------------------

    private static void AbsenceWordingChecks()
    {
        Section("A reading that is absent is never drawn as a zero");

        // The rule from OTHER-MACHINES.md, applied to this page. A drive that will
        // not answer and a brand-new drive both have nothing used; only one of them
        // is a measurement.
        var silent = new DiskSnapshot("C:", 0, 0);
        var line = MachineWording.Drive(silent);
        Check("a silent drive says so", line.Contains("would not answer", StringComparison.Ordinal));
        Check("and never prints a percentage", !line.Contains('%', StringComparison.Ordinal));
        Check("and never prints a zero", !line.Contains('0', StringComparison.Ordinal));

        var nameless = new DiskSnapshot("", 0, 0);
        Check("a drive with no letter still says so",
            MachineWording.Drive(nameless).Contains("would not answer", StringComparison.Ordinal));

        var real = new DiskSnapshot("C:", 745UL * 1024 * 1024 * 1024, 952UL * 1024 * 1024 * 1024);
        Check("a real drive gives numbers", MachineWording.Drive(real).Contains("free of", StringComparison.Ordinal));

        Section("A machine with no battery gets a sentence, not a percentage");

        var none = MachineWording.Battery(BatteryStatus.None, ChassisFacts.From(false, false));
        Check("no battery says so", none.Contains("No battery", StringComparison.Ordinal));
        Check("and does not claim 100%", !none.Contains("100", StringComparison.Ordinal));
        Check("and does not say charging", !none.Contains("harging", StringComparison.Ordinal));

        // The shape a firmware that cannot answer used to produce: no battery, and
        // the charging bit nevertheless set, because 255 is not a set of flags.
        // Islet.Core guards that in Power.ChargingFrom; this is the guard that the
        // page does not undo it by consulting IsCharging before HasBattery.
        var confused = new BatteryStatus(
            HasBattery: false, Source: PowerSource.Unknown, PercentRemaining: 100,
            TimeRemaining: null, IsCharging: true, IsSaverOn: false);
        Check("a machine with no battery is not charging, whatever the flag says",
            !MachineWording.Battery(confused, ChassisFacts.Unknown).Contains("harging", StringComparison.Ordinal));

        var withBay = MachineWording.Battery(BatteryStatus.None, ChassisFacts.From(true, true));
        Check("a laptop with the battery out mentions the bay",
            withBay.Contains("bay", StringComparison.Ordinal));

        Section("Memory is labelled as what Windows can hand out");

        Eq("nothing reported", "Memory not reported", MachineWording.Memory(0));
        Check("and a real figure says usable",
            MachineWording.Memory(16UL * 1024 * 1024 * 1024).Contains("usable", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------

    private static void WordingChecks()
    {
        Section("Counting cores honestly");

        // Environment.ProcessorCount is 12 on this laptop and the chip has 8 cores:
        // four with hyper-threading and four efficiency cores without. Halving — the
        // old rule — gives 6, a number this machine has nothing to do with.
        Eq("this machine", "8 cores (12 threads)", MachineQuestions.DescribeCores(12, 8));
        Eq("a chip with no hyper-threading", "8 cores", MachineQuestions.DescribeCores(8, 8));
        Eq("a plain desktop chip", "6 cores (12 threads)", MachineQuestions.DescribeCores(12, 6));
        Eq("the count would not come", "12 threads", MachineQuestions.DescribeCores(12, null));
        Eq("the count came back as zero", "4 threads", MachineQuestions.DescribeCores(4, 0));

        Section("The line at the top of the feature list");

        Eq("everything works",
            "3 of 3 work on this machine.",
            MachineWording.VerdictSummary(Verdicts(Support.Present, Support.Present, Support.Present)));

        Eq("one missing",
            "2 of 3 work on this machine. 1 cannot work here.",
            MachineWording.VerdictSummary(Verdicts(Support.Present, Support.Present, Support.Absent)));

        Eq("a mixture",
            "1 of 4 work on this machine. 1 cannot work here, 1 answers but cannot be trusted and 1 needs administrator.",
            MachineWording.VerdictSummary(Verdicts(
                Support.Present, Support.Absent, Support.Unreliable, Support.NeedsAdministrator)));

        Eq("and an unasked question is counted apart from a no",
            "1 of 2 work on this machine. 1 could not be determined.",
            MachineWording.VerdictSummary(Verdicts(Support.Present, Support.Unknown)));

        Eq("nothing to count", "Nothing to report.", MachineWording.VerdictSummary([]));

        Section("Joining a list the way it would be read aloud");

        Eq("one", "One", MachineWording.Join(["one"]));
        Eq("two", "One and two", MachineWording.Join(["one", "two"]));
        Eq("three", "One, two and three", MachineWording.Join(["one", "two", "three"]));
        Eq("none", "", MachineWording.Join([]));

        Section("Colour never carries the meaning on its own");

        // Absent is grey, not red: a desktop without a battery is not a fault.
        // Red is kept for the one genuinely bad case, a reading that answers and
        // lies. In a high-contrast theme Good and Warn are the same colour, which
        // is why the pill carries its words as well.
        Eq("supported", "Good", MachineWording.BrushKey(Support.Present));
        Eq("absent is not an error", "Muted", MachineWording.BrushKey(Support.Absent));
        Eq("unasked is not an error either", "Muted", MachineWording.BrushKey(Support.Unknown));
        Eq("a prompt is a warning", "Warn", MachineWording.BrushKey(Support.NeedsAdministrator));
        Eq("a reading that lies is the bad one", "Bad", MachineWording.BrushKey(Support.Unreliable));

        foreach (var level in Enum.GetValues<Support>())
        {
            var headline = new Finding(level, "p", "d").Headline;
            Check($"{level} has words of its own", headline.Length > 2);
        }

        var headlines = Enum.GetValues<Support>()
            .Select(l => new Finding(l, "p", "d").Headline)
            .ToList();
        Eq("and no two statuses read the same", headlines.Count, headlines.Distinct(StringComparer.Ordinal).Count());

        Section("When the facts were taken");

        Eq("just now", "Read just now.", MachineWording.TakenAt(DateTime.UtcNow));
        Eq("a minute", "Read a minute ago.", MachineWording.TakenAt(DateTime.UtcNow.AddMinutes(-1)));
        Eq("ten minutes", "Read 10 minutes ago.", MachineWording.TakenAt(DateTime.UtcNow.AddMinutes(-10)));
        Check("and an old reading gets a clock time",
            MachineWording.TakenAt(DateTime.UtcNow.AddHours(-5)).Contains(" at ", StringComparison.Ordinal));

        Section("The page's own subtitle");

        Check("a desktop says desktop",
            MachineWording.Subtitle(Desktop()).StartsWith("Desktop", StringComparison.Ordinal));
        Check("a laptop says laptop",
            MachineWording.Subtitle(ThisBoard()).StartsWith("Laptop", StringComparison.Ordinal));
        Check("a machine that would not say stays neutral",
            MachineWording.Subtitle(Desktop() with { Chassis = ChassisFacts.Unknown })
                .StartsWith("Windows PC", StringComparison.Ordinal));
    }

    private static List<FeatureVerdict> Verdicts(params Support[] levels) =>
        levels.Select((l, i) => new FeatureVerdict("m", $"f{i}", "n", new Finding(l, "p", "d"))).ToList();

    // ---- machines written out by hand -------------------------------------

    private static ScreenInfo Screen(int number, int width, int height, bool primary) => new()
    {
        Id = $"screen-{number}",
        DeviceName = $@"\\.\DISPLAY{number}",
        Number = number,
        Bounds = new ScreenRect(0, 0, width, height),
        WorkArea = new ScreenRect(0, 0, width, height - 48),
        IsPrimary = primary,
        Scale = 1.0,
    };

    /// <summary>
    /// A tower: no battery, no lid, two monitors neither of which will talk DDC/CI,
    /// an AMD card, no Bluetooth, and a fan helper nobody has started.
    /// </summary>
    private static MachineCapabilities Desktop() => new(
        TakenUtc: DateTime.UtcNow,
        Firmware: new FirmwareIdentity(
            "ASUSTeK COMPUTER INC.", "System Product Name", null,
            "ASUSTeK COMPUTER INC.", "PRIME B550M-A", "Rev X.0x", "AMI", "2803", "08/01/2023"),
        Processor: new ProcessorFacts("AMD Ryzen 5 5600X 6-Core Processor", 12, 6, 32UL * 1024 * 1024 * 1024),
        Chassis: ChassisFacts.From(false, false),
        WindowsBuild: 22631,
        Adapters: [new DisplayAdapter("AMD Radeon RX 6600", "Advanced Micro Devices, Inc.", GpuClass.Discrete)],
        Screens: [Screen(1, 2560, 1440, true), Screen(2, 1920, 1080, false)],
        Drives: [new DiskSnapshot("C:", 200UL * 1024 * 1024 * 1024, 500UL * 1024 * 1024 * 1024)],
        Battery: BatteryStatus.None,
        Network: new NetworkSnapshot(0, 0, true),
        Fans: null,
        FanHelperRunning: false,
        FanReport: null,
        NvidiaToolPresent: false,
        AccessoryBatteries: 0,
        Bluetooth: new BluetoothEvidence(false, 0, 0, "test"),
        Brightness: new BrightnessEvidence(2, 0, "test"));

    /// <summary>A laptop in a dock: three screens, only the built-in one adjustable, battery removed.</summary>
    private static MachineCapabilities Docked() => Desktop() with
    {
        Chassis = ChassisFacts.From(true, true),
        Screens = [Screen(1, 1920, 1080, true), Screen(2, 2560, 1440, false), Screen(3, 1920, 1080, false)],
        Brightness = new BrightnessEvidence(3, 1, "test"),
    };

    /// <summary>A board whose vendor interface answers and reports no fans.</summary>
    private static MachineCapabilities NoFanBoard() => Desktop() with
    {
        FanHelperRunning = true,
        Fans = new FanReadings(FanCount: 0, Fan1Rpm: null, Fan2Rpm: null, ThermalZoneC: 41.0, MaxFan: null, Error: null),
    };

    /// <summary>This laptop, as the service describes it — including the board that was measured.</summary>
    private static MachineCapabilities ThisBoard() => new(
        TakenUtc: DateTime.UtcNow,
        Firmware: new FirmwareIdentity(
            "HP", "Victus by HP Gaming Laptop 15-fa1xxx", "103C_5335M7 HP Victus",
            "HP", "8BB2", "63.43", "AMI", "F.23", "03/30/2026"),
        Processor: new ProcessorFacts("13th Gen Intel(R) Core(TM) i5-13420H", 12, 8, 16UL * 1024 * 1024 * 1024),
        Chassis: ChassisFacts.From(true, true),
        WindowsBuild: 26300,
        Adapters:
        [
            new DisplayAdapter("Intel(R) UHD Graphics", "Intel Corporation", GpuClass.Integrated),
            new DisplayAdapter("NVIDIA GeForce RTX 2050", "NVIDIA", GpuClass.Discrete),
        ],
        Screens: [Screen(1, 1920, 1080, true)],
        Drives: [new DiskSnapshot("C:", 745UL * 1024 * 1024 * 1024, 952UL * 1024 * 1024 * 1024)],
        Battery: new BatteryStatus(true, PowerSource.Mains, 100, null, false, false),
        Network: new NetworkSnapshot(0, 0, true),
        Fans: new FanReadings(FanCount: 2, Fan1Rpm: 5400, Fan2Rpm: 5200, ThermalZoneC: 47.1, MaxFan: true, Error: null),
        FanHelperRunning: true,
        FanReport: FanReportSummary.Parse(RealReport),
        NvidiaToolPresent: true,
        AccessoryBatteries: 1,
        Bluetooth: new BluetoothEvidence(true, 1, 0, "test"),
        Brightness: new BrightnessEvidence(1, 1, "test"));

    // ---- helpers ----

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine(title);
        Console.WriteLine(new string('-', title.Length));
    }

    private static void Check(string what, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine($"  ok    {what}"); }
        else { _failed++; Console.WriteLine($"  FAIL  {what}"); }
    }

    private static void Eq<T>(string what, T expected, T actual)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual))
        {
            _passed++;
            Console.WriteLine($"  ok    {what}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL  {what}: expected {expected}, got {actual}");
        }
    }
}
