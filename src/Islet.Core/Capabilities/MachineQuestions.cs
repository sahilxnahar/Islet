// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Islet.Core;

/// <summary>Everything a module might need to know before offering a switch.</summary>
public enum MachineQuestion
{
    /// <summary>Is there a battery to report on.</summary>
    Battery,

    /// <summary>Is there more than one display, so that "which screen?" is a real question.</summary>
    SecondDisplay,

    /// <summary>Can a screen's backlight actually be driven, as opposed to dimmed with a black sheet.</summary>
    AdjustableBrightness,

    /// <summary>Does the embedded controller answer a fan reading, and can it be believed.</summary>
    FanReadings,

    /// <summary>Can a fan speed be set.</summary>
    FanControl,

    /// <summary>Is there a graphics card as well as whatever is on the processor.</summary>
    DiscreteGpu,

    /// <summary>Can a GPU temperature be read. Islet knows one way, and it is NVIDIA's.</summary>
    GpuTemperature,

    /// <summary>Is there a Bluetooth radio.</summary>
    BluetoothRadio,

    /// <summary>Is anything paired that plays sound.</summary>
    BluetoothAudio,

    /// <summary>Is anything paired that reports its own charge.</summary>
    AccessoryBattery,

    /// <summary>Is a network adapter up.</summary>
    Network,

    /// <summary>Did any fixed drive answer about its free space.</summary>
    DriveReadings,

    /// <summary>DWM rounded corners — Windows 11 and up.</summary>
    RoundedCorners,

    /// <summary>Mica and the acrylic backdrops — Windows 11 22H2 and up.</summary>
    MicaBackdrop,
}

/// <summary>One of Islet's features that rests on hardware, and how it fares here.</summary>
/// <param name="ModuleId">The module's <see cref="IModule.Id"/>, so a page can point at it.</param>
/// <param name="Name">What the feature is called where the user meets it.</param>
/// <param name="Needs">What it needs, in one short phrase.</param>
/// <param name="Finding">The combined answer across every question it depends on.</param>
public sealed record FeatureVerdict(string ModuleId, string Name, string Needs, Finding Finding);

/// <summary>
/// Turning facts into answers. Every method here is a function of its arguments and
/// nothing else.
///
/// That is the whole design. There is one machine to develop on and it is a laptop
/// with a battery, one screen, a discrete GPU, a Bluetooth radio with a phone on it
/// and a board whose fan readings are junk. Every other shape of machine — the
/// desktop, the two-monitor dock, the Ryzen laptop with no NVIDIA tool, the board
/// with no fan interface at all — can only ever be reached by handing these
/// functions a <see cref="MachineCapabilities"/> somebody wrote out by hand, which
/// is exactly what the checks do.
/// </summary>
public static class MachineQuestions
{
    /// <summary>
    /// Boards measured and found to answer the fan-level call with a number that is
    /// not a fan speed.
    ///
    /// One entry, and it is the development machine. On HP board 8BB2 the BIOS
    /// <c>0x2D</c> "get fan level" moved three counts while the CPU thermal zone
    /// moved 45 °C, and <c>0x26</c> "max fan status" answered 01 at idle. Both
    /// measurements are written up in <c>src/Islet.FanProbe/FAN-CONTROL.md</c>. A
    /// reading that does not track is worse than one that is missing, because
    /// nothing downstream can tell it from a real one — so it is reported as
    /// <see cref="Support.Unreliable"/> rather than quietly printed with "rpm"
    /// after it.
    ///
    /// Any board not on this list is given the benefit of the doubt, because the
    /// alternative is calling every unmeasured board a liar.
    /// </summary>
    private static readonly string[] BoardsWhereFanLevelDidNotTrack = ["8BB2"];

    /// <summary>
    /// The same answer for the board this is running on, for anything about to show
    /// a fan speed. The board cannot change while Islet runs, so it is read once.
    /// </summary>
    public static bool FanSpeedIsReliableHere { get; } = FanLevelIsCredible(Hardware.ReadFirmware().Board);

    internal static bool FanLevelIsCredible(string? board)
    {
        var name = FirmwareIdentity.Clean(board);
        if (name is null) return true;

        foreach (var known in BoardsWhereFanLevelDidNotTrack)
        {
            if (string.Equals(name, known, StringComparison.OrdinalIgnoreCase)) return false;
        }

        return true;
    }

    public static IReadOnlyDictionary<MachineQuestion, Finding> Answer(MachineCapabilities facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var answers = new Dictionary<MachineQuestion, Finding>();
        foreach (var question in Enum.GetValues<MachineQuestion>())
        {
            answers[question] = AnswerOne(facts, question);
        }

        return answers;
    }

    public static Finding AnswerOne(MachineCapabilities facts, MachineQuestion question)
    {
        ArgumentNullException.ThrowIfNull(facts);

        return question switch
        {
            MachineQuestion.Battery => BatteryAnswer(facts),
            MachineQuestion.SecondDisplay => SecondDisplayAnswer(facts),
            MachineQuestion.AdjustableBrightness => BrightnessAnswer(facts),
            MachineQuestion.FanReadings => FanReadingAnswer(facts),
            MachineQuestion.FanControl => FanControlAnswer(facts),
            MachineQuestion.DiscreteGpu => DiscreteGpuAnswer(facts),
            MachineQuestion.GpuTemperature => GpuTemperatureAnswer(facts),
            MachineQuestion.BluetoothRadio => BluetoothRadioAnswer(facts),
            MachineQuestion.BluetoothAudio => BluetoothAudioAnswer(facts),
            MachineQuestion.AccessoryBattery => AccessoryAnswer(facts),
            MachineQuestion.Network => NetworkAnswer(facts),
            MachineQuestion.DriveReadings => DriveAnswer(facts),
            MachineQuestion.RoundedCorners => RoundedCornerAnswer(facts),
            MachineQuestion.MicaBackdrop => MicaAnswer(facts),
            _ => Finding.Unsure("nothing", "Islet has no probe for that question."),
        };
    }

    // ---- one method per question ------------------------------------------

    private const string PowerProbe = "Power.Read → GetSystemPowerStatus";

    private static Finding BatteryAnswer(MachineCapabilities facts)
    {
        if (facts.Battery.HasBattery)
        {
            return Finding.Yes(PowerProbe,
                $"Windows reports a battery, currently {facts.Battery.PercentRemaining}%.");
        }

        // The bay matters here. "No battery" on a laptop whose battery has been taken
        // out is a different sentence from "no battery" on a tower, and the firmware
        // knows which is which.
        var bay = facts.Chassis.BatteryBayPresent == true
            ? " The firmware does report a battery bay, so one may simply be out."
            : string.Empty;

        return Finding.No(PowerProbe,
            $"Windows reports no battery on this machine.{bay}");
    }

    private static Finding SecondDisplayAnswer(MachineCapabilities facts)
    {
        const string Probe = "Screens.All → EnumDisplayMonitors";
        var count = facts.Screens.Count;

        if (count >= 2)
            return Finding.Yes(Probe, $"{count} displays are attached, so there is a choice to make.");

        if (count == 1)
            return Finding.No(Probe, "One display is attached, so every \"which screen?\" setting has one answer.");

        return Finding.Unsure(Probe, "No display was enumerated, which should not happen on a running desktop.");
    }

    private static Finding BrightnessAnswer(MachineCapabilities facts)
    {
        if (facts.Brightness is not { } brightness)
        {
            return Finding.Unsure("Display module (not loaded)",
                "The Display module has not registered its brightness probe, so nobody asked the screens.");
        }

        if (brightness.Adjustable > 0)
        {
            if (brightness.Adjustable < brightness.ScreensAsked)
            {
                return Finding.Yes(brightness.Probe,
                    $"{brightness.Adjustable} of {brightness.ScreensAsked} screens answered with a real backlight range.");
            }

            return Finding.Yes(brightness.Probe, brightness.ScreensAsked == 1
                ? "The one attached screen answered with a real backlight range."
                : $"All {brightness.ScreensAsked} attached screens answered with a real backlight range.");
        }

        return Finding.No(brightness.Probe, brightness.ScreensAsked switch
        {
            0 => "No screen is attached, so there is no backlight to drive.",
            1 => "The one attached screen would not give up a backlight range, so only software dimming is left.",
            _ => $"None of the {brightness.ScreensAsked} attached screens would give up a backlight range, so only software dimming is left.",
        });
    }

    private static Finding FanReadingAnswer(MachineCapabilities facts)
    {
        const string Probe = "Sensors.Read \u2192 Islet.Sensors.exe, BIOS hpqBIntM 0x2D";

        var history = facts.FanReport?.Describe() ?? string.Empty;

        // Asked first, and before anything about this session: whether the number
        // means anything is a property of the board, not of whether a helper happens
        // to be up at this moment. A machine whose fan call is known not to track
        // temperature does not become trustworthy by being asked again.
        if (!FanLevelIsCredible(facts.Firmware.Board))
        {
            return Finding.Shaky(Probe,
                $"Board {facts.Firmware.Board} answers the fan call, and the answer is not a fan speed: " +
                "it moved three counts while the CPU zone moved 45 \u00b0C, and the max-fan flag read set at idle. " +
                "Measurements in src/Islet.FanProbe/FAN-CONTROL.md." + history);
        }

        if (!facts.FanHelperRunning && facts.Fans is null)
        {
            return facts.FanReport is not null
                ? Finding.Elevate(Probe,
                    "The elevated helper is not running now, though it has run before." + history)
                : Finding.Elevate(Probe,
                    "Fan readings come from a helper that needs administrator, and nobody has accepted the prompt yet. "
                    + "Asking is the only way to find out, and it may come back saying this board has no fan interface at all.");
        }

        if (facts.Fans is not { } fans)
            return Finding.Unsure(Probe, "The helper is up but has not answered yet." + history);

        if (fans.Error is { Length: > 0 } error)
            return Finding.Unsure(Probe, $"The helper answered with an error: {error}");

        if (!fans.HasFans)
            return Finding.No(Probe, "This board\u2019s vendor interface reports no fans." + history);

        return Finding.Yes(Probe, "The board answers with a fan reading." + history);
    }

    private static Finding FanControlAnswer(MachineCapabilities facts)
    {
        const string Probe = "src/Islet.FanProbe/FAN-CONTROL.md";

        // Not a property of this machine: Islet does not send a fan write anywhere.
        // The slider, the watchdog, the floor and the restore point are all written
        // and all checked, and the path is closed at the last step on purpose.
        if (!FanLevelIsCredible(facts.Firmware.Board))
        {
            return Finding.No(Probe,
                $"Islet sends no fan writes. On board {facts.Firmware.Board} it would be an open loop: " +
                "the only reading available to confirm a write landed is the one already shown to be unreliable, " +
                "so a request for 30% could come back as 98% and be reported as a success. It has.");
        }

        return Finding.No(Probe,
            "Islet sends no fan writes on any machine yet. The control path is built and checked but deliberately closed, " +
            "because it has never been confirmed to do anything on the one board available to test it.");
    }

    private static Finding DiscreteGpuAnswer(MachineCapabilities facts)
    {
        const string Probe = "display driver class key, classified by adapter name";

        if (facts.Adapters.Count == 0)
            return Finding.Unsure(Probe, "No display adapter was found in the registry.");

        var discrete = facts.Adapters.Where(a => a.Class == GpuClass.Discrete).ToList();
        if (discrete.Count > 0)
        {
            return Finding.Yes(Probe,
                $"{string.Join(", ", discrete.Select(a => a.Name))} is installed alongside the processor's own graphics.");
        }

        var names = string.Join(", ", facts.Adapters.Select(a => a.Name));
        return Finding.No(Probe, $"Only {names}, which is not a separate card.");
    }

    private static Finding GpuTemperatureAnswer(MachineCapabilities facts)
    {
        const string Probe = "Temperatures.HasNvidiaGpu → nvidia-smi on disk";

        if (facts.NvidiaToolPresent)
            return Finding.Yes(Probe, "nvidia-smi is installed, which is how Islet reads a GPU temperature.");

        var hasDiscrete = facts.Adapters.Any(a => a.Class == GpuClass.Discrete);
        return Finding.No(Probe, hasDiscrete
            ? "There is a graphics card, but nvidia-smi is not installed and it is the only route Islet knows."
            : "nvidia-smi is not installed, and Islet reads a GPU temperature no other way.");
    }

    private static Finding BluetoothRadioAnswer(MachineCapabilities facts)
    {
        if (facts.Bluetooth is not { } bluetooth)
        {
            return Finding.Unsure("Bluetooth module (not loaded)",
                "The Bluetooth module has not registered its probe, so nobody looked for a radio.");
        }

        if (!bluetooth.HasRadio) return Finding.No(bluetooth.Probe, "No Bluetooth radio answered.");

        return Finding.Yes(bluetooth.Probe, bluetooth.Paired switch
        {
            0 => "A radio answered, with nothing paired to it.",
            1 => "A radio answered, with one device paired to it.",
            _ => $"A radio answered, with {bluetooth.Paired} devices paired to it.",
        });
    }

    private static Finding BluetoothAudioAnswer(MachineCapabilities facts)
    {
        if (facts.Bluetooth is not { } bluetooth)
        {
            return Finding.Unsure("Bluetooth module (not loaded)",
                "The Bluetooth module has not registered its probe, so nobody looked at what is paired.");
        }

        if (!bluetooth.HasRadio)
            return Finding.No(bluetooth.Probe, "There is no Bluetooth radio, so nothing can be paired to it.");

        if (bluetooth.PairedAudio > 0)
        {
            return Finding.Yes(bluetooth.Probe, bluetooth.PairedAudio == 1
                ? "One paired device plays sound."
                : $"{bluetooth.PairedAudio} paired devices play sound.");
        }

        return Finding.No(bluetooth.Probe, bluetooth.Paired switch
        {
            0 => "The radio works, but nothing is paired to it.",
            1 => "One device is paired, and it is not a headset, headphones or a speaker.",
            _ => $"{bluetooth.Paired} devices are paired, and none of them is a headset, headphones or a speaker.",
        });
    }

    private static Finding AccessoryAnswer(MachineCapabilities facts)
    {
        const string Probe = "AccessoryBattery.Read → SetupAPI device properties";

        if (facts.AccessoryBatteries == 0)
            return Finding.No(Probe, "No paired device reports a charge level to Windows.");

        return Finding.Yes(Probe, facts.AccessoryBatteries == 1
            ? "One paired device reports its own charge."
            : $"{facts.AccessoryBatteries} paired devices report their own charge.");
    }

    private static Finding NetworkAnswer(MachineCapabilities facts)
    {
        const string Probe = "DiskAndNetwork.Network → NetworkInterface";

        return facts.Network.HasLink
            ? Finding.Yes(Probe, "A network adapter is up.")
            : Finding.No(Probe, "No network adapter is up, so a throughput readout would be a confident zero.");
    }

    private static Finding DriveAnswer(MachineCapabilities facts)
    {
        const string Probe = "DiskAndNetwork.AllDrives → DriveInfo";

        var answering = facts.Drives.Count(d => d.HasReading);
        if (answering == 0) return Finding.No(Probe, "No fixed drive answered about free space.");

        return Finding.Yes(Probe, answering == 1
            ? "One fixed drive answered about free space."
            : $"{answering} fixed drives answered about free space.");
    }

    private static Finding RoundedCornerAnswer(MachineCapabilities facts)
    {
        const string Probe = "WindowsVersion.Build → Environment.OSVersion";

        return facts.WindowsBuild >= WindowsVersion.Win11
            ? Finding.Yes(Probe, $"Build {facts.WindowsBuild} is Windows 11, where DWM will round a window's corners.")
            : Finding.No(Probe, $"Build {facts.WindowsBuild} is Windows 10, which has no corner preference to set.");
    }

    private static Finding MicaAnswer(MachineCapabilities facts)
    {
        const string Probe = "WindowsVersion.Build → Environment.OSVersion";

        return facts.WindowsBuild >= WindowsVersion.Win11V22H2
            ? Finding.Yes(Probe, $"Build {facts.WindowsBuild} is 22H2 or newer, where the Mica backdrop works.")
            : Finding.No(Probe, $"Build {facts.WindowsBuild} is below 22621, so there is no Mica backdrop.");
    }

    // ---- which graphics adapter is which ----------------------------------

    /// <summary>
    /// Integrated, discrete, or we do not know — from the adapter's own name.
    ///
    /// This is the one classification in the whole service that is a judgement
    /// rather than a measurement, and it is pure so that it can be posed every
    /// awkward name without owning the hardware. The awkward ones are real:
    /// "AMD Radeon(TM) Graphics" is the integrated GPU on a Ryzen laptop while "AMD
    /// Radeon RX 7600" is a card, and "Intel(R) Arc(TM) Graphics" is integrated on
    /// Meteor Lake while "Intel(R) Arc(TM) A770 Graphics" is a card. So the discrete
    /// markers are checked first and they are specific. The name that makes that
    /// order load-bearing rather than merely tidy is "AMD Radeon RX Vega 64", which
    /// carries a discrete marker and an integrated one at once; checked first, the
    /// integrated loop calls a 300-watt card an onboard GPU.
    ///
    /// NVIDIA is decided by vendor rather than by model, because NVIDIA has never
    /// shipped an integrated GPU for an x86 machine — but a virtual or remote
    /// adapter is caught before that, since "NVIDIA" appears in the names of some
    /// of them.
    /// </summary>
    public static GpuClass ClassifyAdapter(string? name, string? provider)
    {
        var text = name?.Trim();
        if (string.IsNullOrEmpty(text)) return GpuClass.Unknown;

        // A software adapter is neither, and saying "discrete" about one is how a
        // remote session grows a graphics card.
        foreach (var marker in VirtualMarkers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase)) return GpuClass.Unknown;
        }

        foreach (var marker in DiscreteMarkers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase)) return GpuClass.Discrete;
        }

        foreach (var marker in IntegratedMarkers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase)) return GpuClass.Integrated;
        }

        if (provider is not null && provider.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
            return GpuClass.Discrete;

        if (text.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return GpuClass.Discrete;

        return GpuClass.Unknown;
    }

    private static readonly string[] VirtualMarkers =
    [
        "Basic Display",
        "Basic Render",
        "Remote Display",
        "Mirror",
        "DameWare",
        "Parsec",
        "Virtual Display",
        "VMware SVGA",
        "VirtualBox",
        "Hyper-V Video",
        "Citrix",
        "IDD",
    ];

    private static readonly string[] DiscreteMarkers =
    [
        "GeForce",
        "Quadro",
        "Tesla",
        "NVIDIA RTX",
        "Radeon RX",
        "Radeon Pro",
        "FirePro",
        "Arc(TM) A",
        "Arc(TM) B",
        "Arc A",
        "Arc B",
    ];

    private static readonly string[] IntegratedMarkers =
    [
        "UHD Graphics",
        "Iris",
        "HD Graphics",
        "Radeon(TM) Graphics",
        "Radeon Graphics",
        "Vega",
        "Arc(TM) Graphics",
        "Adreno",
        "Mali",
        "Qualcomm",
    ];

    // ---- what the features need -------------------------------------------

    /// <summary>
    /// Every feature in Islet whose existence depends on the hardware, and the
    /// questions it rests on.
    ///
    /// A feature with several questions takes the worst answer: a brightness slider
    /// on a machine with no adjustable screen is useless whatever else is true. The
    /// combining rule is <see cref="Combine"/>, and it is pure.
    /// </summary>
    public static IReadOnlyList<(string ModuleId, string Name, string Needs, MachineQuestion[] Questions)> Features { get; } =
    [
        ("island", "Battery on the island", "a battery", [MachineQuestion.Battery]),
        ("menubar", "Battery readout in the menu bar", "a battery", [MachineQuestion.Battery]),
        ("island", "Choose which screen the island sits on", "more than one display", [MachineQuestion.SecondDisplay]),
        ("menubar", "Choose which screen the bar sits on", "more than one display", [MachineQuestion.SecondDisplay]),
        ("display", "Per-screen brightness", "a backlight that answers", [MachineQuestion.AdjustableBrightness]),
        ("display", "Software dimming", "nothing — it is a black sheet over the screen", []),
        ("island", "Fan speeds", "a vendor fan interface, and administrator", [MachineQuestion.FanReadings]),
        ("island", "Set the fan speed", "a fan write that can be confirmed", [MachineQuestion.FanControl]),
        ("watch", "GPU temperature", "nvidia-smi", [MachineQuestion.GpuTemperature]),
        ("bluetooth", "Disconnect Bluetooth before sleep", "a Bluetooth radio", [MachineQuestion.BluetoothRadio]),
        ("bluetooth", "Keep headphones from waking the machine", "paired Bluetooth audio", [MachineQuestion.BluetoothAudio]),
        ("island", "Accessory battery", "a paired device that reports its charge", [MachineQuestion.AccessoryBattery]),
        ("menubar", "Network throughput readout", "a network adapter that is up", [MachineQuestion.Network]),
        ("menubar", "Disk space readout", "a fixed drive that answers", [MachineQuestion.DriveReadings]),
        ("island", "Rounded corners and Mica", "Windows 11 22H2", [MachineQuestion.RoundedCorners, MachineQuestion.MicaBackdrop]),
    ];

    public static IReadOnlyList<FeatureVerdict> Verdicts(MachineCapabilities facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var verdicts = new List<FeatureVerdict>();
        foreach (var (moduleId, name, needs, questions) in Features)
        {
            var findings = questions.Select(q => AnswerOne(facts, q)).ToList();
            verdicts.Add(new FeatureVerdict(moduleId, name, needs, Combine(findings)));
        }

        return verdicts;
    }

    /// <summary>
    /// The worst of several answers, and why that order.
    ///
    /// Absent wins outright: one missing piece of hardware is enough. Then
    /// <see cref="Support.Unreliable"/>, because a feature resting on a number that
    /// cannot be believed is worse than one waiting on a UAC prompt — the prompt is
    /// at least a thing the user can act on. Then NeedsAdministrator, then Unknown.
    /// A feature with no questions at all works everywhere, which is why an empty
    /// list is Present rather than Unknown.
    /// </summary>
    public static Finding Combine(IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);

        if (findings.Count == 0)
            return Finding.Yes("no hardware needed", "This works on any machine Islet runs on.");

        foreach (var level in new[] { Support.Absent, Support.Unreliable, Support.NeedsAdministrator, Support.Unknown })
        {
            foreach (var finding in findings)
            {
                if (finding.Level == level) return finding;
            }
        }

        return findings[0];
    }

    /// <summary>"8 cores (12 threads)", or "12 threads" when the core count would not come.</summary>
    public static string DescribeCores(int logical, int? physical)
    {
        var culture = CultureInfo.CurrentCulture;

        if (physical is not { } cores || cores <= 0)
            return string.Create(culture, $"{logical} threads");

        return cores == logical
            ? string.Create(culture, $"{cores} cores")
            : string.Create(culture, $"{cores} cores ({logical} threads)");
    }
}
