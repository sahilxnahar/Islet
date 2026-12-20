// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.FanProbe;

/// <summary>
/// Why a fan is being told to do what it is being told to do.
/// </summary>
public enum FanReason
{
    /// <summary>Nobody has asked for anything; the BIOS owns the fans.</summary>
    Automatic,

    /// <summary>The user's percentage, applied as asked.</summary>
    UserPercent,

    /// <summary>The user's percentage, raised to the firmware's own floor for this temperature.</summary>
    RaisedToFloor,

    /// <summary>Too hot. The percentage is abandoned and the BIOS curve takes over.</summary>
    ThermalOverride,

    /// <summary>Still too hot to hand control back, though below the limit.</summary>
    ThermalCooldown,

    /// <summary>Max fans, which beats everything except the thermal override — and agrees with it.</summary>
    MaxFan,

    /// <summary>Islet stopped renewing its request, so the fans go back to the BIOS.</summary>
    LeaseExpired,

    /// <summary>Time jumped — the machine slept. Hand back and make Islet ask again.</summary>
    TimeJump,

    /// <summary>No usable temperature reading, so holding a level is not defensible.</summary>
    NoTemperature,
}

/// <summary>What the control loop should do on this tick.</summary>
/// <param name="TakeControl">
/// False means hand the fans back: send the reset level and the automatic fan mode.
/// </param>
/// <param name="Level">The level to command, when <paramref name="TakeControl"/> is true.</param>
/// <param name="MaxFan">Whether the firmware's own max-fan flag should be on.</param>
public sealed record FanAction(bool TakeControl, byte Level, bool MaxFan, FanReason Reason)
{
    public string Describe() => Reason switch
    {
        FanReason.Automatic => "automatic (BIOS)",
        FanReason.UserPercent => $"holding level {Level}",
        FanReason.RaisedToFloor => $"holding level {Level}, raised to the automatic floor",
        FanReason.ThermalOverride => "TOO HOT — percentage abandoned, BIOS curve has the fans",
        FanReason.ThermalCooldown => "cooling down after an override; BIOS still has the fans",
        FanReason.MaxFan => $"max fans (level {Level})",
        FanReason.LeaseExpired => "Islet stopped asking — fans returned to the BIOS",
        FanReason.TimeJump => "the clock jumped (sleep?) — fans returned to the BIOS",
        FanReason.NoTemperature => "no temperature reading — fans returned to the BIOS",
        _ => Reason.ToString(),
    };
}

/// <summary>
/// The temperatures at which the user stops being allowed to choose, and the
/// readings they are compared against.
/// </summary>
/// <param name="GpuLimitC">GPU die temperature at or above which the percentage is abandoned.</param>
/// <param name="CpuZoneLimitC">ACPI CPU-zone temperature at or above which the percentage is abandoned.</param>
/// <param name="ReleaseHysteresisC">
/// How far below the limit things must fall before the user's percentage is honoured again.
/// </param>
public sealed record ThermalLimits(double GpuLimitC, double CpuZoneLimitC, double ReleaseHysteresisC)
{
    /// <summary>
    /// The limits this machine's own hardware asks for. Both numbers are read off
    /// the hardware rather than chosen for feel — see <c>FAN-CONTROL.md</c>:
    ///
    ///   GPU 87 °C   nvidia-smi reports, for this RTX 2050, verbatim:
    ///                 GPU Target Temperature Specification : 87 C
    ///                 GPU Slowdown Temp                    : 97 C
    ///                 GPU Shutdown Temp                    : 100 C
    ///               87 is the temperature NVIDIA says this part's cooling is
    ///               supposed to hold. Above it the fans are, by the GPU vendor's
    ///               own definition, no longer keeping up — and there is still a
    ///               10 °C margin before anything throttles and 13 before it stops.
    ///
    ///   CPU 95 °C   measured, not published. This board exposes NO ACPI trip
    ///               points: MSAcpi_ThermalZoneTemperature answers with a live
    ///               CurrentTemperature but no _PSV and no _CRT, so there is no
    ///               firmware number to defer to and one had to be derived from
    ///               behaviour instead.
    ///
    ///               Under a deliberate all-core load the ACPI zone TZ01 was
    ///               watched going from 52.1 °C to 97.1 °C and sitting there — it
    ///               reached 97.1 and stopped, twelve samples in a row, then came
    ///               back down when the load ended. A second session measured the
    ///               same 97.1 °C ceiling independently. So 97.1 is where this
    ///               firmware holds the line under its own curve, and the i5-13420H
    ///               in it has a 100 °C Tjmax.
    ///
    ///               95 sits just below the ceiling the BIOS itself defends, with
    ///               5 °C left to Tjmax. The honest consequence, which belongs in
    ///               the open: on this machine a sustained all-core load reaches
    ///               97 °C under the BIOS's OWN fan curve, so the override will fire
    ///               and the user's percentage will simply not apply during one.
    ///               That is the feature working, not failing.
    ///
    /// Neither is a number a user may change. That is the whole point of them.
    /// </summary>
    public static ThermalLimits Hardware { get; } = new(GpuLimitC: 87.0, CpuZoneLimitC: 95.0, ReleaseHysteresisC: 8.0);
}

/// <summary>A temperature sample, with either reading possibly missing.</summary>
public sealed record Temps(double? GpuC, double? CpuZoneC)
{
    public bool Any => GpuC is not null || CpuZoneC is not null;

    /// <summary>The hotter of the two as a fraction of its own limit, for the floor table.</summary>
    public double Hottest => Math.Max(GpuC ?? double.MinValue, CpuZoneC ?? double.MinValue);
}

/// <summary>
/// What the firmware does on its own at a given temperature, learned by watching it.
///
/// Requirement four — never undercut the BIOS at load — needs an answer to "what
/// would the BIOS be doing right now?", and the firmware will not answer
/// hypothetical questions. So the helper watches: every time the fans are under
/// automatic control it records the level the firmware picked and the temperature
/// it picked it at. While holding a user's level, the recorded level for the
/// current temperature becomes a floor.
///
/// Until something has been observed, the seed curve below is used instead. It is
/// deliberately not a guess at this board's curve: it is a floor that rises with
/// temperature and is low enough to be quiet when the machine is cool, so a user
/// who has only just switched the feature on still cannot hold the fans at 2000
/// rpm through a thermal ramp.
/// </summary>
public sealed class FloorTable
{
    /// <summary>Ten-degree buckets from 30 °C to 99 °C, plus everything below and above.</summary>
    internal const int BucketCount = 8;

    private readonly byte[] _observed = new byte[BucketCount];

    /// <summary>The coolest and hottest temperatures anything has been observed at.</summary>
    private double _coldestSeen = double.MaxValue;
    private double _hottestSeen = double.MinValue;

    /// <summary>The lowest and highest automatic levels ever seen.</summary>
    private byte _lowestLevel = byte.MaxValue;
    private byte _highestLevel;

    /// <summary>
    /// How far apart two observations must be before the pair says anything about
    /// a curve. Fifteen degrees is a wide enough span that a real fan controller
    /// must have responded to it.
    /// </summary>
    private const double CredibleSpanC = 15.0;

    /// <summary>
    /// And by how much the level must have moved across that span. Three counts is
    /// above the ±1 jitter the readings carry at rest.
    /// </summary>
    private const int CredibleLevelSpan = 3;

    /// <summary>
    /// Whether what has been observed is evidence of an automatic curve at all.
    ///
    /// This exists because of what board 8BB2 actually does. Its BIOS command 0x2D
    /// answers 52–54 whether the CPU zone is at 52 °C or at 97 °C — watched across
    /// a 45 °C swing, the number moved by three counts of noise and no more. It is
    /// not reporting a live fan speed.
    ///
    /// Learning a floor from that is worse than not having one. The table fills up
    /// with "the firmware runs at 54 everywhere", and then every request the user
    /// makes gets raised to 54 — so a 30 % slider reports "holding, raised to the
    /// automatic floor" and changes nothing at all. A feature that looks like it is
    /// working and is not is the worst of the available outcomes, so the floor
    /// declines to use observations until they look like a curve, and falls back to
    /// the seed until they do.
    /// </summary>
    public bool IsCredible =>
        _hottestSeen - _coldestSeen >= CredibleSpanC
        && _highestLevel - _lowestLevel >= CredibleLevelSpan;

    /// <summary>What the observations look like, for the log and the status line.</summary>
    public string DescribeEvidence() =>
        _hottestSeen <= double.MinValue
            ? "nothing observed yet"
            : string.Create(CultureInfo.InvariantCulture,
                $"levels {_lowestLevel}–{_highestLevel} seen across {_coldestSeen:F0}–{_hottestSeen:F0} °C"
                + $" — {(IsCredible ? "a curve" : "not a curve")}");

    /// <summary>
    /// The floor used before anything has been observed in a bucket. Levels are the
    /// same units the firmware uses: hundreds of rpm, roughly.
    /// </summary>
    private static readonly byte[] Seed = [20, 20, 22, 26, 32, 38, 46, 55];

    internal static int BucketFor(double celsius) => celsius switch
    {
        < 40 => 0,
        < 50 => 1,
        < 60 => 2,
        < 70 => 3,
        < 80 => 4,
        < 85 => 5,
        < 90 => 6,
        _ => 7,
    };

    /// <summary>Records what the firmware chose, on its own, at this temperature.</summary>
    public void Observe(double celsius, byte automaticLevel)
    {
        if (automaticLevel is 0 or 0xFF) return;

        _coldestSeen = Math.Min(_coldestSeen, celsius);
        _hottestSeen = Math.Max(_hottestSeen, celsius);
        _lowestLevel = Math.Min(_lowestLevel, automaticLevel);
        _highestLevel = Math.Max(_highestLevel, automaticLevel);

        var bucket = BucketFor(celsius);

        // The highest level the firmware has been seen to choose in this bucket is
        // the honest floor: a single low sample taken as the fan spins up would let
        // a user hold the fans below what the BIOS settled on a moment later.
        if (automaticLevel > _observed[bucket]) _observed[bucket] = automaticLevel;
    }

    /// <summary>
    /// The level the fans must not go below at this temperature.
    ///
    /// Observations are used only once they look like a curve; see
    /// <see cref="IsCredible"/>. Until then this is the seed, which rises with
    /// temperature and is the same floor a brand-new install gets.
    /// </summary>
    public byte FloorFor(double celsius)
    {
        var bucket = BucketFor(celsius);
        var credible = IsCredible;
        var floor = Math.Max(credible ? _observed[bucket] : (byte)0, Seed[bucket]);

        // A floor is monotonic in temperature whatever the observations say: if 70 °C
        // was once seen to need level 40, then 80 °C needs at least 40 too, even if
        // nothing has ever been recorded at 80.
        for (var lower = 0; lower < bucket; lower++)
            floor = Math.Max(floor, Math.Max(credible ? _observed[lower] : (byte)0, Seed[lower]));

        return floor;
    }

    /// <summary>
    /// Everything worth persisting — the buckets AND the evidence that says whether
    /// they mean anything.
    ///
    /// Saving the buckets alone was the first version of this and it was wrong:
    /// reloading them without the span they were learned over would have made every
    /// restart start out un-credible and throw away a real curve, or worse, reload
    /// a flat table as though it had been earned.
    /// </summary>
    public (byte[] Buckets, double Coldest, double Hottest, byte Lowest, byte Highest) Capture() =>
        ([.. _observed], _coldestSeen, _hottestSeen, _lowestLevel, _highestLevel);

    public void Restore(byte[]? buckets, double coldest, double hottest, byte lowest, byte highest)
    {
        if (buckets is null) return;

        for (var i = 0; i < Math.Min(buckets.Length, BucketCount); i++) _observed[i] = buckets[i];

        _coldestSeen = coldest;
        _hottestSeen = hottest;
        _lowestLevel = lowest;
        _highestLevel = highest;
    }
}

/// <summary>
/// The whole of the decision, with no firmware, no clock and no files in it.
///
/// Everything that decides whether a fan spins is in this one pure function so it
/// can be checked without a laptop in the room. <c>run-checks.ps1</c> exercises the
/// percentage conversion, the thermal override at and above the limit, the floor,
/// the lease expiry and the sleep jump. If a safety property is not visible here,
/// it is not a safety property — it is a hope.
/// </summary>
public static class FanPlan
{
    /// <summary>
    /// The highest level this program will ever command. OmenMon's shipped
    /// configuration uses 55 as the maximum for the same family of boards
    /// (<c>ConfigData.FanLevelMax = 55</c>), and this machine has been observed
    /// answering <c>get fan level</c> with 53 and 51 while the firmware's own max-fan
    /// flag was set — so 55 is at or just above what the hardware actually does.
    ///
    /// Commanding above the true maximum is not how a fan gets damaged, but it is
    /// how a number stops meaning anything, so the slider stops here.
    /// </summary>
    public const byte MaxLevel = 55;

    /// <summary>
    /// The lowest level this program will ever command, and the reason a 0 % slider
    /// is not an "off" switch.
    ///
    /// OmenMon ships 20 as the minimum manual level (<c>ConfigData.FanLevelMin</c>).
    /// Fans stopped dead next to a discrete GPU is a state this program will not
    /// put a machine into, so 0 % means "the quietest the firmware will take", not
    /// "no cooling".
    /// </summary>
    public const byte MinLevel = 20;

    /// <summary>The byte pair that means "you have it back", per OmenMon's own reset.</summary>
    public const byte ResetLevel = 0xFF;

    /// <summary>
    /// Turns a percentage into a fan level, and refuses to turn any percentage into
    /// a dangerous one.
    ///
    /// Zero and one both come out as <see cref="MinLevel"/>: the clamp, not the
    /// multiplication, is what makes the bottom of the slider safe.
    /// </summary>
    public static byte LevelForPercent(int percent)
    {
        var clampedPercent = Math.Clamp(percent, 0, 100);
        var raw = (int)Math.Round(clampedPercent / 100.0 * MaxLevel, MidpointRounding.AwayFromZero);
        return (byte)Math.Clamp(raw, MinLevel, MaxLevel);
    }

    /// <summary>The percentage a level corresponds to, for showing a number back to a person.</summary>
    public static int PercentForLevel(byte level) =>
        (int)Math.Round(Math.Clamp(level, (byte)0, MaxLevel) / (double)MaxLevel * 100, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Everything the loop knows, on one tick.
    /// </summary>
    /// <param name="WantsControl">Whether Islet has asked for a held percentage at all.</param>
    /// <param name="Percent">The percentage asked for.</param>
    /// <param name="MaxFanRequested">Whether the "max fans" toggle is on.</param>
    /// <param name="Temps">The current readings.</param>
    /// <param name="Now">Monotonic time — <see cref="Environment.TickCount64"/>, not the wall clock.</param>
    /// <param name="LeaseExpiresAt">
    /// Monotonic time at which the user's request goes stale unless Islet renews it.
    /// </param>
    /// <param name="OverrideUntil">
    /// Monotonic time before which the thermal override stays latched, whatever the
    /// temperature now says.
    /// </param>
    /// <param name="SecondsSinceLastTick">
    /// How long the loop actually slept. Much longer than intended means the machine
    /// suspended, and a fan level set before a sleep is not a fan level anyone chose
    /// for after it.
    /// </param>
    public readonly record struct Inputs(
        bool WantsControl,
        int Percent,
        bool MaxFanRequested,
        Temps Temps,
        long Now,
        long LeaseExpiresAt,
        long OverrideUntil,
        double SecondsSinceLastTick);

    /// <summary>The longest a tick may overrun before it is treated as a sleep.</summary>
    public const double SleepJumpSeconds = 20.0;

    /// <summary>How long the thermal override stays latched once it has fired.</summary>
    public const int OverrideLatchSeconds = 30;

    /// <summary>
    /// Decides what to do. Reads nothing, writes nothing, and is the only place the
    /// order of the five safety rules is written down.
    /// </summary>
    public static FanAction Decide(Inputs input, ThermalLimits limits, FloorTable floor)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(floor);

        // 1. The clock jumped further than a tick can account for. The machine most
        //    likely slept. Hand back and make Islet ask again from scratch.
        if (input.SecondsSinceLastTick > SleepJumpSeconds)
            return Release(FanReason.TimeJump);

        // 2. Too hot — before anything else, and regardless of what was asked for.
        //    This is checked ahead of the max-fan toggle too, because handing the
        //    fans to the BIOS at 90 °C is never worse than max: the BIOS will run
        //    them at least as hard, and it also gets to throttle.
        var tooHot = IsOverLimit(input.Temps, limits);
        if (tooHot) return Release(FanReason.ThermalOverride);

        // 3. Still latched from a recent override. Coming straight back to 30 % the
        //    instant a reading dips below the limit would just oscillate across it.
        if (input.Now < input.OverrideUntil) return Release(FanReason.ThermalCooldown);

        // 4. Nothing asked for.
        if (!input.WantsControl && !input.MaxFanRequested) return Release(FanReason.Automatic);

        // 5. Islet stopped renewing. It may have crashed, hung, or been killed; the
        //    fans are not its to keep by default.
        if (input.Now >= input.LeaseExpiresAt) return Release(FanReason.LeaseExpired);

        // 6. No temperature at all. Holding a level while blind to the thing the
        //    level exists to manage is not something to do, so do not.
        if (!input.Temps.Any) return Release(FanReason.NoTemperature);

        // 7. Max fans, which is always available and ignores the percentage.
        if (input.MaxFanRequested)
            return new FanAction(TakeControl: true, MaxLevel, MaxFan: true, FanReason.MaxFan);

        // 8. The percentage, raised to whatever the firmware itself would be doing.
        var wanted = LevelForPercent(input.Percent);
        var floorLevel = floor.FloorFor(input.Temps.Hottest);

        return floorLevel > wanted
            ? new FanAction(TakeControl: true, floorLevel, MaxFan: false, FanReason.RaisedToFloor)
            : new FanAction(TakeControl: true, wanted, MaxFan: false, FanReason.UserPercent);
    }

    /// <summary>
    /// Whether either reading is at or above its limit. "At" counts: a limit the
    /// temperature is allowed to sit exactly on is not a limit.
    /// </summary>
    public static bool IsOverLimit(Temps temps, ThermalLimits limits)
    {
        ArgumentNullException.ThrowIfNull(temps);
        ArgumentNullException.ThrowIfNull(limits);

        if (temps.GpuC is { } gpu && gpu >= limits.GpuLimitC) return true;
        if (temps.CpuZoneC is { } cpu && cpu >= limits.CpuZoneLimitC) return true;
        return false;
    }

    /// <summary>Whether things have cooled far enough to honour a percentage again.</summary>
    public static bool HasCooledEnough(Temps temps, ThermalLimits limits)
    {
        ArgumentNullException.ThrowIfNull(temps);
        ArgumentNullException.ThrowIfNull(limits);

        if (temps.GpuC is { } gpu && gpu > limits.GpuLimitC - limits.ReleaseHysteresisC) return false;
        if (temps.CpuZoneC is { } cpu && cpu > limits.CpuZoneLimitC - limits.ReleaseHysteresisC) return false;
        return true;
    }

    private static FanAction Release(FanReason reason) =>
        new(TakeControl: false, ResetLevel, MaxFan: false, reason);

    internal static string Format(double? celsius) =>
        celsius is { } c ? c.ToString("F1", CultureInfo.InvariantCulture) + " °C" : "—";
}
