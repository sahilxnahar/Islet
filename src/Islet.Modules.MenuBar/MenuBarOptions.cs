// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Islet.Core;

namespace Islet.Modules.MenuBar;

/// <summary>How one readout is shown, and where its colour bands sit.</summary>
internal sealed class ReadoutSettings
{
    public bool Enabled { get; set; }

    public ShowAs Show { get; set; } = ShowAs.Value;

    /// <summary>Where amber starts. In the readout's own unit — always Celsius for a temperature.</summary>
    public double Medium { get; set; }

    /// <summary>Where red starts.</summary>
    public double High { get; set; }

    internal ReadoutSettings Copy() => new()
    {
        Enabled = Enabled,
        Show = Show,
        Medium = Medium,
        High = High,
    };
}

/// <summary>
/// The menu bar's own settings, in <c>%APPDATA%\Islet\menubar-settings.json</c>.
///
/// Its own file rather than more fields on Islet.Core's shared settings, for the
/// reason the alerts and tray-tidy modules have one: sixteen readouts with a
/// display mode and two thresholds each is a shape nothing else in the suite
/// carries, and adding a seventeenth should not change a file every other module
/// reads. The strip itself — which monitor it takes and how tall it is — stays in
/// the shared settings, because that is a property of the window and not of what
/// is printed on it.
///
/// The first load migrates the old on/off switches out of the shared settings, so
/// an existing user's bar comes back looking the way they left it.
/// </summary>
internal sealed class MenuBarOptions
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Islet",
        "menubar-settings.json");

    /// <summary>Keyed by <see cref="ReadoutKind"/> name, so the file reads as prose.</summary>
    public Dictionary<string, ReadoutSettings> Readouts { get; set; } = [];

    public bool ShowLogo { get; set; } = true;

    /// <summary>The short word in front of each number. Off leaves the numbers alone.</summary>
    public bool ShowLabels { get; set; } = true;

    /// <summary>
    /// One item per metric rather than one run of text. Off, CPU and its
    /// temperature share an item; on, they are two, each with its own bar.
    /// </summary>
    public bool SplitMetrics { get; set; }

    /// <summary>Gap between items, in device-independent pixels.</summary>
    public double Spacing { get; set; } = 16;

    public TemperatureUnit Temperature { get; set; } = TemperatureUnit.Celsius;

    public NetworkUnit Network { get; set; } = NetworkUnit.MegabytesPerSecond;

    public MemoryBasis Memory { get; set; } = MemoryBasis.InUse;

    /// <summary>
    /// The rate at which a network bar is full, in megabytes per second. 12.5 MB/s
    /// is a hundred megabits, which is what most home connections top out near.
    /// </summary>
    public double NetworkFullScale { get; set; } = 12.5;

    /// <summary>
    /// The rate at which a disk bar is full, in megabytes per second. 500 is a
    /// sedate figure for an NVMe drive and a generous one for anything older.
    /// </summary>
    public double DiskFullScale { get; set; } = 500;

    public bool Use24Hour { get; set; } = true;

    /// <summary>
    /// Seconds between samples. One of 1, 2, 5 or 10 — the choice is deliberately
    /// four buttons rather than a slider, because the difference that matters is
    /// between "every second" and "every ten", not between seven and eight.
    /// </summary>
    public int UpdateSeconds { get; set; } = 2;

    /// <summary>Bar width, in device-independent pixels.</summary>
    public double BarWidth { get; set; } = 36;

    /// <summary>Set once the old shared-settings switches have been folded in.</summary>
    public bool Migrated { get; set; }

    // ------------------------------------------------------------------

    /// <summary>
    /// The settings for one readout, filling in the shipped defaults for anything
    /// the file does not mention — including a readout added in a later version.
    /// </summary>
    internal ReadoutSettings For(ReadoutKind kind)
    {
        var key = kind.ToString();

        if (Readouts.TryGetValue(key, out var found)) return found;

        var fresh = Default(kind);
        Readouts[key] = fresh;
        return fresh;
    }

    /// <summary>
    /// What each readout looks like out of the box.
    ///
    /// The default set is small on purpose: CPU, memory, battery and the clock.
    /// Everything else is one tick away and nothing is hidden, but a strip that
    /// arrives with fourteen numbers on it is a strip the user switches off.
    /// </summary>
    internal static ReadoutSettings Default(ReadoutKind kind) => kind switch
    {
        ReadoutKind.Cpu => new ReadoutSettings { Enabled = true, Show = ShowAs.Value, Medium = 60, High = 85 },
        ReadoutKind.CpuTemp => new ReadoutSettings { Show = ShowAs.Value, Medium = 70, High = 85 },
        ReadoutKind.Gpu => new ReadoutSettings { Show = ShowAs.Value, Medium = 60, High = 85 },
        ReadoutKind.GpuTemp => new ReadoutSettings { Show = ShowAs.Value, Medium = 70, High = 85 },
        ReadoutKind.Memory => new ReadoutSettings { Enabled = true, Show = ShowAs.Value, Medium = 70, High = 88 },
        ReadoutKind.Disk => new ReadoutSettings { Show = ShowAs.Value, Medium = 80, High = 92 },
        ReadoutKind.DiskIo => new ReadoutSettings { Show = ShowAs.Value, Medium = 100, High = 400 },
        ReadoutKind.Network => new ReadoutSettings { Show = ShowAs.Value, Medium = 5, High = 25 },
        ReadoutKind.Fan => new ReadoutSettings { Show = ShowAs.Value, Medium = 3000, High = 4500 },
        ReadoutKind.Power => new ReadoutSettings { Show = ShowAs.Value, Medium = 30, High = 55 },

        // Low is the bad news for these three, so medium sits above high.
        ReadoutKind.Battery => new ReadoutSettings { Enabled = true, Show = ShowAs.Value, Medium = 30, High = 15 },
        ReadoutKind.BatteryTime => new ReadoutSettings { Show = ShowAs.Value, Medium = 60, High = 20 },
        ReadoutKind.Peripheral => new ReadoutSettings { Show = ShowAs.Value, Medium = 30, High = 15 },

        ReadoutKind.BatteryTemp => new ReadoutSettings { Show = ShowAs.Value, Medium = 40, High = 48 },
        ReadoutKind.Devices => new ReadoutSettings { Show = ShowAs.Value, Medium = 6, High = 10 },
        ReadoutKind.Usb => new ReadoutSettings { Show = ShowAs.Value, Medium = 6, High = 10 },
        ReadoutKind.Date => new ReadoutSettings { Show = ShowAs.Value },
        ReadoutKind.Clock => new ReadoutSettings { Enabled = true, Show = ShowAs.Value },
        _ => new ReadoutSettings { Show = ShowAs.Value },
    };

    /// <summary>The four rates offered, in seconds.</summary>
    internal static readonly int[] Rates = [1, 2, 5, 10];

    internal static int NearestRate(double seconds)
    {
        var best = Rates[0];
        var distance = double.MaxValue;

        foreach (var rate in Rates)
        {
            var d = Math.Abs(rate - seconds);
            if (d < distance)
            {
                distance = d;
                best = rate;
            }
        }

        return best;
    }

    /// <summary>
    /// Pulls a hand-edited or out-of-date file back into a shape the bar can draw.
    /// Separate from Load so the checks can run it over anything.
    /// </summary>
    internal void Sanitise()
    {
        UpdateSeconds = NearestRate(UpdateSeconds);
        Spacing = Math.Clamp(Spacing, 2, 48);
        BarWidth = Math.Clamp(BarWidth, 10, 120);
        NetworkFullScale = Math.Clamp(NetworkFullScale, 0.1, 1250);
        DiskFullScale = Math.Clamp(DiskFullScale, 1, 8000);

        Readouts ??= [];

        // A key the enum does not know is from a newer version or a typo; either
        // way, drawing it is not possible, so it goes.
        foreach (var key in Readouts.Keys.ToList())
        {
            if (!Enum.TryParse<ReadoutKind>(key, out _) || Readouts[key] is null) Readouts.Remove(key);
        }

        foreach (var kind in MenuBar.Readouts.Offered)
        {
            var settings = For(kind);

            if (!Enum.IsDefined(settings.Show)) settings.Show = ShowAs.Value;

            if (double.IsNaN(settings.Medium) || double.IsNaN(settings.High))
            {
                var fallback = Default(kind);
                settings.Medium = fallback.Medium;
                settings.High = fallback.High;
            }
        }
    }

    internal static MenuBarOptions Load(Settings shared)
    {
        MenuBarOptions options;

        try
        {
            options = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<MenuBarOptions>(File.ReadAllText(FilePath), Json) ?? new MenuBarOptions()
                : new MenuBarOptions();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write($"menu bar: settings unreadable ({ex.GetType().Name}), using defaults");
            options = new MenuBarOptions();
        }

        if (!options.Migrated && shared is not null) options.MigrateFrom(shared);

        options.Sanitise();
        return options;
    }

    /// <summary>
    /// Folds the switches that used to live in the shared settings into this file,
    /// once. Everything the user had on stays on; the readouts that did not exist
    /// before keep their defaults, which is off.
    /// </summary>
    internal void MigrateFrom(Settings shared)
    {
        ArgumentNullException.ThrowIfNull(shared);

        ShowLogo = shared.MenuBarShowLogo;
        Use24Hour = shared.MenuBarUse24Hour;
        UpdateSeconds = NearestRate(shared.MenuBarUpdateSeconds);

        For(ReadoutKind.Cpu).Enabled = shared.MenuBarShowCpu;
        For(ReadoutKind.Memory).Enabled = shared.MenuBarShowMemory;
        For(ReadoutKind.Gpu).Enabled = shared.MenuBarShowGpu;
        For(ReadoutKind.Disk).Enabled = shared.MenuBarShowDisk;
        For(ReadoutKind.Network).Enabled = shared.MenuBarShowNetwork;
        For(ReadoutKind.Battery).Enabled = shared.MenuBarShowBattery;
        For(ReadoutKind.Date).Enabled = shared.MenuBarShowDate;
        For(ReadoutKind.Clock).Enabled = shared.MenuBarShowClock;

        // "Fans and temperature" was one switch over two things; it becomes two.
        For(ReadoutKind.Fan).Enabled = shared.MenuBarShowFans;
        For(ReadoutKind.CpuTemp).Enabled = shared.MenuBarShowFans;

        Migrated = true;
    }

    internal void Save()
    {
        try
        {
            AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"menu bar: settings not saved ({ex.GetType().Name})");
        }
    }
}
