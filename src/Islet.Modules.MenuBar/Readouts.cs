// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;

namespace Islet.Modules.MenuBar;

/// <summary>Everything the bar knows how to show. The order here is the order on the bar.</summary>
internal enum ReadoutKind
{
    Cpu,
    CpuTemp,
    Gpu,
    GpuTemp,
    Memory,
    Disk,
    Network,
    Fan,
    Power,
    Battery,
    BatteryTime,
    BatteryTemp,
    Peripheral,
    Devices,
    Date,
    Clock,

    /// <summary>
    /// Not a reading: the badge shown while game mode is on. It is in the enum
    /// so the strip can carry it like anything else, and excluded everywhere a
    /// readout is offered or sampled.
    /// </summary>
    Game,
}

/// <summary>Which of the three colour bands a value falls in.</summary>
internal enum Band
{
    Normal,
    Medium,
    High,
}

/// <summary>Value, bar, or both — chosen per readout.</summary>
internal enum ShowAs
{
    Value,
    Bar,
    Both,
}

internal enum TemperatureUnit
{
    Celsius,
    Fahrenheit,
}

/// <summary>
/// Megabytes per second or megabits per second. These are not the same number and
/// they are not even a clean factor of eight apart: MB/s here is binary (1 MB =
/// 1 048 576 bytes, matching the rest of Islet) and Mbps is decimal (1 Mb =
/// 1 000 000 bits, as every network vendor on earth uses it), so the ratio is 8.389.
/// Both conventions are the standard one in their own context; mixing them silently
/// is what makes a network readout meaningless, so the unit is always printed.
/// </summary>
internal enum NetworkUnit
{
    MegabytesPerSecond,
    Megabits,
}

/// <summary>
/// Two genuinely different questions about memory.
///
/// <see cref="InUse"/> is physical RAM that is not free — Task Manager's "In use".
/// It includes what Windows is holding as cache on your behalf, so it is the answer
/// to "how much of my RAM is doing something".
///
/// <see cref="Committed"/> is the commit charge: memory that processes have actually
/// asked for and Windows has promised to back. It is the answer to "how much are my
/// applications using", it can legitimately exceed installed RAM, and it is the
/// number that predicts whether the next allocation fails.
/// </summary>
internal enum MemoryBasis
{
    InUse,
    Committed,
}

/// <summary>One finished thing to draw on the bar.</summary>
/// <param name="Fraction">0–1 for the bar, or null when this readout has no sensible scale.</param>
internal sealed record ReadoutItem(
    ReadoutKind Kind,
    string Label,
    string Text,
    double? Fraction,
    Band Band,
    bool ShowValue,
    bool ShowBar,
    string Tooltip);

/// <summary>
/// One sample of everything the bar can show. Every field is nullable and null
/// always means "this machine did not produce a number", never zero: a fan at
/// 0 rpm, a network at 0 bytes and a battery at 0% are all real readings, and a
/// readout that cannot tell them apart from a missing sensor lies to the user.
/// </summary>
internal sealed record MenuBarSample
{
    public DateTime Now { get; init; } = DateTime.Now;

    public double? CpuPercent { get; init; }
    public double? CpuTempC { get; init; }

    public double? GpuPercent { get; init; }
    public double? GpuTempC { get; init; }

    public double? MemoryInUsePercent { get; init; }
    public ulong MemoryInUseBytes { get; init; }
    public double? MemoryCommittedPercent { get; init; }
    public ulong MemoryCommittedBytes { get; init; }

    public double? DiskUsedPercent { get; init; }
    public ulong DiskFreeBytes { get; init; }

    public double? NetDownBytesPerSecond { get; init; }
    public double? NetUpBytesPerSecond { get; init; }

    public int? FanRpm { get; init; }

    /// <summary>Whole-system draw in watts, from the battery's own charge/discharge rate.</summary>
    public double? PowerWatts { get; init; }
    public bool PowerIsCharge { get; init; }

    public int? BatteryPercent { get; init; }
    public bool BatteryCharging { get; init; }
    public TimeSpan? BatteryTime { get; init; }
    public double? BatteryTempC { get; init; }

    public int? PeripheralPercent { get; init; }
    public string? PeripheralName { get; init; }

    public int? DeviceCount { get; init; }
}

/// <summary>
/// The whole of the bar's logic that does not touch a sensor, a window or a clock
/// it did not get handed: unit conversion, colour bands, formatting, and the
/// decision about which readouts appear at all.
///
/// It is all static and all pure, which is the point — this is where the bugs that
/// matter live (a Fahrenheit conversion the wrong way round, a threshold that is
/// off by one at the boundary, a dash that sits on the bar forever because a
/// sensor this laptop does not have returned null), and all of it is checked by
/// tests\Checks.cs without a screen.
/// </summary>
internal static class Readouts
{
    // ------------------------------------------------------------------
    // Units
    // ------------------------------------------------------------------

    internal static double ToFahrenheit(double celsius) => (celsius * 9.0 / 5.0) + 32.0;

    internal static double ToCelsius(double fahrenheit) => (fahrenheit - 32.0) * 5.0 / 9.0;

    /// <summary>Binary megabytes, as Islet uses everywhere else.</summary>
    internal const double BytesPerMegabyte = 1024d * 1024d;

    /// <summary>Decimal megabits, as network equipment is universally rated.</summary>
    internal const double BitsPerMegabit = 1_000_000d;

    internal static double ToMegabitsPerSecond(double bytesPerSecond) =>
        bytesPerSecond * 8.0 / BitsPerMegabit;

    internal static double MegabitsToBytesPerSecond(double megabitsPerSecond) =>
        megabitsPerSecond * BitsPerMegabit / 8.0;

    internal static double ToMegabytesPerSecond(double bytesPerSecond) =>
        bytesPerSecond / BytesPerMegabyte;

    internal static double MegabytesToBytesPerSecond(double megabytesPerSecond) =>
        megabytesPerSecond * BytesPerMegabyte;

    // ------------------------------------------------------------------
    // Colour bands
    // ------------------------------------------------------------------

    /// <summary>
    /// Which band a value falls in.
    ///
    /// Exactly on a threshold counts as having reached it: 85 with a high threshold
    /// of 85 is High, not Medium. The alternative — strictly greater — means a
    /// threshold the user typed can never be hit by a sensor that reports whole
    /// numbers, which is most of them.
    ///
    /// <paramref name="lowIsBad"/> flips the comparison for the metrics where
    /// running out is the problem: battery percentage, battery time, a peripheral's
    /// charge. The thresholds are still written medium-then-high, so for those a
    /// medium of 30 and a high of 15 mean "amber under 30, red under 15".
    /// </summary>
    internal static Band BandFor(double value, double medium, double high, bool lowIsBad)
    {
        if (double.IsNaN(value)) return Band.Normal;

        if (lowIsBad)
        {
            // A file edited by hand can have them the wrong way round; the stricter
            // of the two is the red one either way.
            var red = Math.Min(medium, high);
            var amber = Math.Max(medium, high);

            if (value <= red) return Band.High;
            if (value <= amber) return Band.Medium;
            return Band.Normal;
        }

        var hot = Math.Max(medium, high);
        var warm = Math.Min(medium, high);

        if (value >= hot) return Band.High;
        if (value >= warm) return Band.Medium;
        return Band.Normal;
    }

    /// <summary>0–1 for the bar. Null in, null out — an absent reading draws nothing.</summary>
    internal static double? Fraction(double? value, double scale)
    {
        if (value is not { } v || double.IsNaN(v)) return null;
        if (scale <= 0) return null;
        return Math.Clamp(v / scale, 0, 1);
    }

    // ------------------------------------------------------------------
    // Formatting
    // ------------------------------------------------------------------

    /// <summary>What an absent reading is never allowed to become.</summary>
    internal const string Absent = "";

    internal static string Percent(double? value) =>
        value is { } v && !double.IsNaN(v)
            ? Math.Clamp(Math.Round(v), 0, 100).ToString("0", CultureInfo.CurrentCulture) + "%"
            : Absent;

    /// <summary>
    /// A temperature in the user's unit. Rounded to a whole degree: the sensors
    /// behind these are accurate to about a degree on a good day, and a tenth of a
    /// degree on a menu bar is three pixels of false precision.
    /// </summary>
    internal static string Temperature(double? celsius, TemperatureUnit unit)
    {
        if (celsius is not { } c || double.IsNaN(c)) return Absent;

        var value = unit == TemperatureUnit.Fahrenheit ? ToFahrenheit(c) : c;
        var suffix = unit == TemperatureUnit.Fahrenheit ? "°F" : "°C";

        return value.ToString("0", CultureInfo.CurrentCulture) + suffix;
    }

    /// <summary>A network rate in the chosen unit, always with the unit printed.</summary>
    internal static string NetworkRate(double? bytesPerSecond, NetworkUnit unit)
    {
        if (bytesPerSecond is not { } b || double.IsNaN(b) || b < 0) return Absent;

        if (unit == NetworkUnit.Megabits)
        {
            var mbit = ToMegabitsPerSecond(b);

            if (mbit >= 1000) return (mbit / 1000).ToString("0.0", CultureInfo.CurrentCulture) + " Gbps";
            if (mbit >= 10) return mbit.ToString("0", CultureInfo.CurrentCulture) + " Mbps";
            if (mbit >= 0.1) return mbit.ToString("0.0", CultureInfo.CurrentCulture) + " Mbps";
            return "0 Mbps";
        }

        var mb = ToMegabytesPerSecond(b);

        if (mb >= 1024) return (mb / 1024).ToString("0.0", CultureInfo.CurrentCulture) + " GB/s";
        if (mb >= 1) return mb.ToString("0.0", CultureInfo.CurrentCulture) + " MB/s";

        var kb = b / 1024d;
        if (Math.Round(kb) >= 1) return kb.ToString("0", CultureInfo.CurrentCulture) + " KB/s";
        return "0 KB/s";
    }

    /// <summary>
    /// "2h 14m", "48m". Windows reports the remaining time as a signed number of
    /// seconds and is quite capable of answering with a day and a half while the
    /// charge settles, so anything past two days is treated as the firmware
    /// guessing rather than as a reading.
    /// </summary>
    internal static string Duration(TimeSpan? span)
    {
        if (span is not { } t) return Absent;
        if (t < TimeSpan.Zero || t > TimeSpan.FromHours(48)) return Absent;

        var hours = (int)t.TotalHours;
        var minutes = t.Minutes;

        if (hours > 0)
        {
            return string.Create(CultureInfo.CurrentCulture, $"{hours}h {minutes:00}m");
        }

        return minutes.ToString("0", CultureInfo.CurrentCulture) + "m";
    }

    internal static string Watts(double? watts)
    {
        if (watts is not { } w || double.IsNaN(w) || w < 0) return Absent;
        return w >= 100
            ? w.ToString("0", CultureInfo.CurrentCulture) + " W"
            : w.ToString("0.0", CultureInfo.CurrentCulture) + " W";
    }

    internal static string Rpm(int? rpm)
    {
        if (rpm is not { } r || r < 0) return Absent;
        return r.ToString("0", CultureInfo.CurrentCulture) + " rpm";
    }

    internal static string Count(int? count) =>
        count is { } c && c >= 0 ? c.ToString("0", CultureInfo.CurrentCulture) : Absent;

    internal static string Bytes(ulong bytes) => SystemStats.FormatBytes(bytes);

    // ------------------------------------------------------------------
    // What each readout is called and how it behaves
    // ------------------------------------------------------------------

    /// <summary>
    /// The short word in front of the value. "Hide the icon" in the settings turns
    /// these off and leaves the numbers on their own.
    /// </summary>
    internal static string LabelFor(ReadoutKind kind, MemoryBasis memory = MemoryBasis.InUse) => kind switch
    {
        ReadoutKind.Cpu => "CPU",
        ReadoutKind.CpuTemp => "CPU°",
        ReadoutKind.Gpu => "GPU",
        ReadoutKind.GpuTemp => "GPU°",

        // The label says which question is being answered. "RAM 61%" and
        // "COMMIT 61%" are different claims and must not look identical.
        ReadoutKind.Memory => memory == MemoryBasis.Committed ? "COMMIT" : "RAM",

        ReadoutKind.Disk => "DISK",
        ReadoutKind.Network => "NET",
        ReadoutKind.Fan => "FAN",
        ReadoutKind.Power => "PWR",
        ReadoutKind.Battery => "BAT",
        ReadoutKind.BatteryTime => "LEFT",
        ReadoutKind.BatteryTemp => "BAT°",
        ReadoutKind.Peripheral => "DEV",
        ReadoutKind.Devices => "BT",
        ReadoutKind.Date => "",
        ReadoutKind.Clock => "",
        _ => "",
    };

    /// <summary>True for the readouts where a small number is the bad news.</summary>
    internal static bool LowIsBad(ReadoutKind kind) => kind
        is ReadoutKind.Battery
        or ReadoutKind.BatteryTime
        or ReadoutKind.Peripheral;

    /// <summary>The value at which a bar is full.</summary>
    internal static double ScaleFor(ReadoutKind kind, MenuBarOptions options) => kind switch
    {
        ReadoutKind.Cpu or ReadoutKind.Gpu or ReadoutKind.Memory or ReadoutKind.Disk => 100,
        ReadoutKind.Battery or ReadoutKind.Peripheral => 100,
        ReadoutKind.CpuTemp or ReadoutKind.GpuTemp => 100,
        ReadoutKind.BatteryTemp => 60,
        ReadoutKind.Network => options.NetworkFullScale,
        ReadoutKind.Fan => 6000,
        ReadoutKind.Power => 80,
        ReadoutKind.BatteryTime => 240,
        ReadoutKind.Devices => 8,
        _ => 0,
    };

    /// <summary>
    /// The number the colour bands and the bar are applied to, in the unit the
    /// thresholds are written in. Deliberately not the displayed string's unit:
    /// thresholds stay in Celsius and in megabytes per second whichever way the
    /// user has chosen to read them, so switching to Fahrenheit does not silently
    /// turn an 85° threshold into a trivial one.
    /// </summary>
    internal static double? LevelFor(ReadoutKind kind, MenuBarSample s, MenuBarOptions o) => kind switch
    {
        ReadoutKind.Cpu => s.CpuPercent,
        ReadoutKind.CpuTemp => s.CpuTempC,
        ReadoutKind.Gpu => s.GpuPercent,
        ReadoutKind.GpuTemp => s.GpuTempC,
        ReadoutKind.Memory => o.Memory == MemoryBasis.Committed ? s.MemoryCommittedPercent : s.MemoryInUsePercent,
        ReadoutKind.Disk => s.DiskUsedPercent,
        ReadoutKind.Network => Busiest(s) is { } b ? ToMegabytesPerSecond(b) : null,
        ReadoutKind.Fan => s.FanRpm,
        ReadoutKind.Power => s.PowerWatts,
        ReadoutKind.Battery => s.BatteryPercent,
        ReadoutKind.BatteryTime => s.BatteryTime?.TotalMinutes,
        ReadoutKind.BatteryTemp => s.BatteryTempC,
        ReadoutKind.Peripheral => s.PeripheralPercent,
        ReadoutKind.Devices => s.DeviceCount,
        _ => null,
    };

    private static double? Busiest(MenuBarSample s)
    {
        if (s.NetDownBytesPerSecond is null && s.NetUpBytesPerSecond is null) return null;
        return Math.Max(s.NetDownBytesPerSecond ?? 0, s.NetUpBytesPerSecond ?? 0);
    }

    // ------------------------------------------------------------------
    // The text of one readout
    // ------------------------------------------------------------------

    /// <summary>
    /// The value as it is printed, or <see cref="Absent"/> — the empty string — when
    /// this machine did not produce one. An empty answer here is what keeps the
    /// readout off the bar entirely rather than leaving a dash on it forever.
    /// </summary>
    internal static string TextFor(ReadoutKind kind, MenuBarSample s, MenuBarOptions o)
    {
        switch (kind)
        {
            case ReadoutKind.Cpu:
                return Percent(s.CpuPercent);

            case ReadoutKind.CpuTemp:
                return Temperature(s.CpuTempC, o.Temperature);

            case ReadoutKind.Gpu:
                return Percent(s.GpuPercent);

            case ReadoutKind.GpuTemp:
                return Temperature(s.GpuTempC, o.Temperature);

            case ReadoutKind.Memory:
            {
                var committed = o.Memory == MemoryBasis.Committed;
                var percent = committed ? s.MemoryCommittedPercent : s.MemoryInUsePercent;
                var bytes = committed ? s.MemoryCommittedBytes : s.MemoryInUseBytes;

                if (percent is null) return Absent;
                return bytes > 0 ? Percent(percent) + "  " + Bytes(bytes) : Percent(percent);
            }

            case ReadoutKind.Disk:
            {
                if (s.DiskUsedPercent is null) return Absent;
                return s.DiskFreeBytes > 0
                    ? Percent(s.DiskUsedPercent) + "  " + Bytes(s.DiskFreeBytes) + " free"
                    : Percent(s.DiskUsedPercent);
            }

            case ReadoutKind.Network:
            {
                if (s.NetDownBytesPerSecond is null && s.NetUpBytesPerSecond is null) return Absent;
                return "↓ " + NetworkRate(s.NetDownBytesPerSecond ?? 0, o.Network) +
                       "  ↑ " + NetworkRate(s.NetUpBytesPerSecond ?? 0, o.Network);
            }

            case ReadoutKind.Fan:
                return Rpm(s.FanRpm);

            case ReadoutKind.Power:
            {
                var text = Watts(s.PowerWatts);
                if (text.Length == 0) return Absent;
                return s.PowerIsCharge ? "+" + text : text;
            }

            case ReadoutKind.Battery:
            {
                if (s.BatteryPercent is null) return Absent;
                return Percent(s.BatteryPercent) + (s.BatteryCharging ? " ⚡" : string.Empty);
            }

            case ReadoutKind.BatteryTime:
                return Duration(s.BatteryTime);

            case ReadoutKind.BatteryTemp:
                return Temperature(s.BatteryTempC, o.Temperature);

            case ReadoutKind.Peripheral:
                return Percent(s.PeripheralPercent);

            case ReadoutKind.Devices:
                return Count(s.DeviceCount);

            case ReadoutKind.Date:
                return s.Now.ToString("ddd d MMM", CultureInfo.CurrentCulture);

            case ReadoutKind.Clock:
                return s.Now.ToString(o.Use24Hour ? "HH:mm" : "h:mm tt", CultureInfo.CurrentCulture);

            default:
                return Absent;
        }
    }

    /// <summary>The hover text, which is where the units and the caveats go.</summary>
    internal static string TooltipFor(ReadoutKind kind, MenuBarSample s, MenuBarOptions o) => kind switch
    {
        ReadoutKind.Cpu => "Processor load across all cores",
        ReadoutKind.CpuTemp => "CPU package area, from the ACPI thermal zone",
        ReadoutKind.Gpu => "Graphics load, from nvidia-smi",
        ReadoutKind.GpuTemp => "Graphics temperature, from nvidia-smi",
        ReadoutKind.Memory => o.Memory == MemoryBasis.Committed
            ? "Commit charge — memory applications have asked for. Can exceed installed RAM."
            : "Physical memory in use, including what Windows is holding as cache",
        ReadoutKind.Disk => "System drive: share used, and free space",
        ReadoutKind.Network => o.Network == NetworkUnit.Megabits
            ? "Network throughput in megabits per second"
            : "Network throughput in megabytes per second",
        ReadoutKind.Fan => "Fastest system fan",
        ReadoutKind.Power => s.PowerIsCharge
            ? "Charging the battery at this rate"
            : "Whole-system draw, measured at the battery",
        ReadoutKind.Battery => "Battery charge",
        ReadoutKind.BatteryTime => "Estimated time remaining, as Windows reports it",
        ReadoutKind.BatteryTemp => "Battery temperature, from the ACPI battery driver",
        ReadoutKind.Peripheral => s.PeripheralName is { Length: > 0 } name
            ? name + " battery"
            : "Bluetooth peripheral battery",
        ReadoutKind.Devices => "Connected Bluetooth devices",
        ReadoutKind.Date => "Today",
        ReadoutKind.Clock => "Clock",
        _ => string.Empty,
    };

    // ------------------------------------------------------------------
    // The whole bar
    // ------------------------------------------------------------------

    /// <summary>
    /// Pairs that become one run of text when the user has not asked for every
    /// metric to be split out. The second of each pair is folded into the first.
    /// </summary>
    private static readonly (ReadoutKind Primary, ReadoutKind Extra)[] Pairs =
    [
        (ReadoutKind.Cpu, ReadoutKind.CpuTemp),
        (ReadoutKind.Gpu, ReadoutKind.GpuTemp),
        (ReadoutKind.Battery, ReadoutKind.BatteryTime),
    ];

    /// <summary>
    /// Every readout a user can switch on, in bar order. <see cref="ReadoutKind.Game"/>
    /// is not one of them: it is a badge the window adds, not something sampled.
    /// </summary>
    internal static readonly ReadoutKind[] Offered =
        [.. Enum.GetValues<ReadoutKind>().Where(k => k != ReadoutKind.Game)];

    /// <summary>
    /// Everything to draw, left to right.
    ///
    /// A readout is on the bar only if it is switched on <em>and</em> produced a
    /// value. An enabled readout whose sensor this machine does not have is left
    /// out of the list, not added with a dash in it — which is the whole reason
    /// this returns a list rather than filling in a fixed row of labels.
    /// </summary>
    internal static IReadOnlyList<ReadoutItem> Build(MenuBarSample sample, MenuBarOptions options)
    {
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentNullException.ThrowIfNull(options);

        var folded = new HashSet<ReadoutKind>();

        if (!options.SplitMetrics)
        {
            foreach (var (primary, extra) in Pairs)
            {
                if (options.For(primary).Enabled && options.For(extra).Enabled &&
                    TextFor(primary, sample, options).Length > 0 &&
                    TextFor(extra, sample, options).Length > 0)
                {
                    folded.Add(extra);
                }
            }
        }

        var items = new List<ReadoutItem>(8);

        foreach (var kind in Offered)
        {
            if (folded.Contains(kind)) continue;

            var settings = options.For(kind);
            if (!settings.Enabled) continue;

            var text = TextFor(kind, sample, options);
            if (text.Length == 0) continue;

            foreach (var (primary, extra) in Pairs)
            {
                if (primary == kind && folded.Contains(extra))
                {
                    text += "  " + TextFor(extra, sample, options);
                }
            }

            var level = LevelFor(kind, sample, options);
            var band = level is { } v
                ? BandFor(v, settings.Medium, settings.High, LowIsBad(kind))
                : Band.Normal;

            var scale = ScaleFor(kind, options);
            var fraction = Fraction(level, scale);

            // A bar with nothing to measure against is not drawn, whatever the
            // user asked for — an empty track is the "dash forever" problem in
            // another costume. The value comes back on in its place.
            var wantsBar = settings.Show is ShowAs.Bar or ShowAs.Both && fraction is not null;
            var wantsValue = settings.Show is ShowAs.Value or ShowAs.Both || !wantsBar;

            items.Add(new ReadoutItem(
                Kind: kind,
                Label: options.ShowLabels ? LabelFor(kind, options.Memory) : string.Empty,
                Text: text,
                Fraction: fraction,
                Band: band,
                ShowValue: wantsValue,
                ShowBar: wantsBar,
                Tooltip: TooltipFor(kind, sample, options)));
        }

        return items;
    }
}
