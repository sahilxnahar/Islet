// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;

namespace Islet.Modules.Alerts;

/// <summary>The five things worth being told about.</summary>
public enum AlertKind
{
    ProcessorLoad = 0,
    Temperature = 1,
    Memory = 2,
    DiskSpace = 3,
    Battery = 4,
}

/// <summary>
/// Which side of the threshold is the bad side.
///
/// Load, temperature and memory are bad when they go up; free disk and battery are
/// bad when they go down. Keeping that as data rather than five copies of the same
/// comparison is what lets one evaluator serve every rule.
/// </summary>
internal enum Direction
{
    AboveIsBad = 0,
    BelowIsBad = 1,
}

/// <summary>One rule, as the user has it set.</summary>
public sealed class RuleSetting
{
    public bool Enabled { get; set; } = true;

    /// <summary>Per cent for load, memory and battery; °C for temperature; GB for disk.</summary>
    public double Threshold { get; set; }

    /// <summary>
    /// How long the reading has to stay past the threshold before anything is said.
    ///
    /// This is the entire difference between a useful alert and a nuisance. Every
    /// one of these readings spikes in normal use — a browser starting pins the
    /// processor, a game pins the GPU, a copy fills memory — and a notification for
    /// any of that would be noise the user switches off within a day.
    /// </summary>
    public int SustainSeconds { get; set; }

    internal TimeSpan Sustain => TimeSpan.FromSeconds(Math.Max(0, SustainSeconds));
}

/// <summary>Every rule in one object, so the engine can be handed its whole configuration.</summary>
public sealed class RuleSet
{
    /// <summary>90% for five minutes. A build, a video export or a game will sit at
    /// 100% for a minute at a time and that is the machine working, not failing.</summary>
    public RuleSetting Processor { get; set; } = new() { Enabled = true, Threshold = 90, SustainSeconds = 300 };

    /// <summary>
    /// 93 °C for three minutes.
    ///
    /// The number matters more than any other default here. This laptop's GPU idles
    /// in the fifties and reaches the mid-eighties under a sustained load, which is
    /// the card doing exactly what it was built to do; a threshold anywhere near
    /// there would fire through every evening of gaming and get the whole module
    /// switched off. 93 °C is above anything normal use produces on this hardware
    /// and still well below the shutdown region.
    /// </summary>
    public RuleSetting Temperature { get; set; } = new() { Enabled = true, Threshold = 93, SustainSeconds = 180 };

    /// <summary>90% for five minutes. Windows will happily sit at 85% all day with
    /// cache it would hand back the moment anything asked.</summary>
    public RuleSetting Memory { get; set; } = new() { Enabled = true, Threshold = 90, SustainSeconds = 300 };

    /// <summary>
    /// Ten gigabytes free, for ten minutes.
    ///
    /// Gigabytes rather than a percentage on purpose: 5% of a 2 TB disk is a hundred
    /// gigabytes and nothing to report, while 5% of a 128 GB tablet is six and far
    /// too late. What actually hurts is the absolute number — Windows Update wants
    /// several gigabytes, and a machine under about ten starts failing at things.
    /// </summary>
    public RuleSetting DiskSpace { get; set; } = new() { Enabled = true, Threshold = 10, SustainSeconds = 600 };

    /// <summary>20% on battery, for two minutes. Early enough to be useful, and well
    /// clear of the 10% at which Windows puts up its own warning.</summary>
    public RuleSetting Battery { get; set; } = new() { Enabled = true, Threshold = 20, SustainSeconds = 120 };

    public RuleSetting For(AlertKind kind) => kind switch
    {
        AlertKind.ProcessorLoad => Processor,
        AlertKind.Temperature => Temperature,
        AlertKind.Memory => Memory,
        AlertKind.DiskSpace => DiskSpace,
        AlertKind.Battery => Battery,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>True when every rule is switched off, so the module can stop sampling.</summary>
    public bool AllDisabled =>
        !Processor.Enabled && !Temperature.Enabled && !Memory.Enabled &&
        !DiskSpace.Enabled && !Battery.Enabled;

    public static IReadOnlyList<AlertKind> AllKinds { get; } =
    [
        AlertKind.ProcessorLoad,
        AlertKind.Temperature,
        AlertKind.Memory,
        AlertKind.DiskSpace,
        AlertKind.Battery,
    ];
}

/// <summary>
/// One pass of every sensor, stamped with the time it was taken.
///
/// The timestamp belongs to the sample, not to the engine: that is what makes the
/// whole of this file testable without hardware and without waiting five minutes
/// for a rule to mature. Every field is nullable because every sensor can be
/// absent — no discrete GPU, no battery, a drive that will not answer — and a
/// missing reading must never be treated as a reading of zero.
/// </summary>
public readonly record struct AlertSample(
    DateTime At,
    double? CpuPercent = null,
    double? MemoryPercent = null,
    double? TemperatureCelsius = null,
    string? TemperatureSensor = null,
    double? DiskFreeGigabytes = null,
    string? DiskName = null,
    double? BatteryPercent = null,
    bool OnMains = true);

/// <summary>Something that fired. Also what the history list holds.</summary>
public sealed record AlertEvent(AlertKind Kind, DateTime At, double Value, string Title, string Message);

/// <summary>
/// The rule engine: a sequence of readings in, the occasional alert out.
///
/// Pure logic over a clock it is handed, holding nothing but the per-rule state
/// below. Nothing in here reads a sensor, touches a file, or knows what a
/// notification is.
///
/// <para><b>Firing.</b> A rule fires when its reading stays past the threshold for
/// the whole of its sustain period. Any sample on the good side resets the streak,
/// so a one-second spike while something launches can never reach the end of it.</para>
///
/// <para><b>Re-arming — the part worth arguing about.</b> Once a rule fires it is
/// latched and says nothing more, however long the condition lasts. A notification
/// every tick until the disk is emptied would be worse than silence. It re-arms
/// only when the reading comes back past the threshold by a margin
/// (<see cref="Descriptor.Margin"/>) and stays there for <see cref="ReArmSettle"/>.
///
/// The margin is there because without it a reading sitting on the threshold —
/// 89.8, 90.1, 89.7, 90.2 — would re-arm and re-fire on its own noise, which is the
/// classic way this kind of feature becomes unusable. The settle period on top of it
/// means the shortest possible gap between two alerts from one rule is the settle
/// period plus the full sustain period: six minutes for the processor rule, eleven
/// for the disk. That is a cap on how often this module can ever interrupt someone,
/// and it falls out of the rule rather than being bolted on as a cooldown.</para>
///
/// <para><b>Unknown readings.</b> A null breaks the breach streak but does not count
/// towards recovery: a sensor that stopped answering is not evidence that anything
/// got better, and a latched rule stays latched until a real reading says otherwise.</para>
/// </summary>
public sealed class AlertEngine
{
    /// <summary>
    /// How long a recovered reading must stay recovered before the rule will speak
    /// again. A minute is long enough to outlast the dip at the end of a workload
    /// and short enough that a genuine second episode is still reported.
    /// </summary>
    public static TimeSpan ReArmSettle { get; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Longest gap between samples that still counts as continuous.
    ///
    /// Without this, a machine that slept for an hour with the processor busy wakes
    /// up, takes one sample, finds the streak started an hour ago and fires — on the
    /// strength of a single reading. A gap longer than this restarts every streak,
    /// because nothing was observed in between. It also covers the clock going
    /// backwards, which is why the comparison is on the absolute difference.
    /// </summary>
    public static TimeSpan MaxSampleGap { get; } = TimeSpan.FromSeconds(60);

    /// <summary>The fixed facts about a rule: which way is bad, its unit, its margin.</summary>
    internal sealed record Descriptor(
        AlertKind Kind,
        Direction Direction,
        double Margin,
        string Title);

    /// <summary>
    /// Margins, chosen per rule rather than as one number:
    ///
    ///   Processor  10 points — the noisiest reading of the five by a distance.
    ///   Temperature 5 °C     — silicon does not jitter by more than that at rest.
    ///   Memory      5 points — moves in steps as processes start and stop.
    ///   Disk        5 GB     — enough that deleting one video re-arms it, not one log.
    ///   Battery    10 points — a charge that has to visibly recover, not tick up one.
    /// </summary>
    internal static IReadOnlyList<Descriptor> Descriptors { get; } =
    [
        new(AlertKind.ProcessorLoad, Direction.AboveIsBad, 10, "Processor is busy"),
        new(AlertKind.Temperature, Direction.AboveIsBad, 5, "Running hot"),
        new(AlertKind.Memory, Direction.AboveIsBad, 5, "Memory is nearly full"),
        new(AlertKind.DiskSpace, Direction.BelowIsBad, 5, "Disk is nearly full"),
        new(AlertKind.Battery, Direction.BelowIsBad, 10, "Battery is low"),
    ];

    private sealed class RuleState
    {
        public DateTime? BreachingSince { get; set; }
        public DateTime? RecoveredSince { get; set; }
        public bool Latched { get; set; }
    }

    private readonly Dictionary<AlertKind, RuleState> _state = [];
    private DateTime? _lastSampleAt;

    /// <summary>True while that rule has fired and has not yet re-armed. For tests and the UI.</summary>
    public bool IsLatched(AlertKind kind) => _state.TryGetValue(kind, out var s) && s.Latched;

    /// <summary>Forgets every streak and latch. Used when the module stops or the rules change shape.</summary>
    public void Reset()
    {
        _state.Clear();
        _lastSampleAt = null;
    }

    /// <summary>
    /// Feed one reading in. Returns the alerts that fired on this sample — almost
    /// always none, which is the point.
    /// </summary>
    public IReadOnlyList<AlertEvent> Evaluate(RuleSet rules, AlertSample sample)
    {
        ArgumentNullException.ThrowIfNull(rules);

        // A gap means we stopped watching: sleep, hibernation, a stalled timer, or
        // the clock being set. Nothing observed in between, so nothing is sustained.
        var continuous = _lastSampleAt is { } last &&
                         (sample.At - last).Duration() <= MaxSampleGap;
        _lastSampleAt = sample.At;

        List<AlertEvent>? fired = null;

        foreach (var descriptor in Descriptors)
        {
            var rule = rules.For(descriptor.Kind);
            if (!_state.TryGetValue(descriptor.Kind, out var state))
            {
                state = new RuleState();
                _state[descriptor.Kind] = state;
            }

            // A switched-off rule keeps no state at all, so switching it back on
            // starts from a clean sheet rather than resuming a streak from before.
            if (!rule.Enabled)
            {
                state.BreachingSince = null;
                state.RecoveredSince = null;
                state.Latched = false;
                continue;
            }

            if (!continuous)
            {
                state.BreachingSince = null;
                state.RecoveredSince = null;
            }

            var value = ValueFor(descriptor.Kind, sample);
            if (value is not { } reading)
            {
                // Unknown. Breaks the streak; proves nothing about recovery.
                state.BreachingSince = null;
                state.RecoveredSince = null;
                continue;
            }

            var breaching = IsBreaching(descriptor, rule, reading, sample);
            var recovered = IsRecovered(descriptor, rule, reading);

            if (state.Latched)
            {
                state.BreachingSince = null;

                if (!recovered)
                {
                    state.RecoveredSince = null;
                    continue;
                }

                state.RecoveredSince ??= sample.At;
                if (sample.At - state.RecoveredSince >= ReArmSettle)
                {
                    state.Latched = false;
                    state.RecoveredSince = null;
                }

                continue;
            }

            state.RecoveredSince = null;

            if (!breaching)
            {
                state.BreachingSince = null;
                continue;
            }

            state.BreachingSince ??= sample.At;
            if (sample.At - state.BreachingSince < rule.Sustain) continue;

            state.Latched = true;
            state.BreachingSince = null;

            fired ??= [];
            fired.Add(new AlertEvent(
                descriptor.Kind,
                sample.At,
                reading,
                descriptor.Title,
                Describe(descriptor.Kind, rule, reading, sample)));
        }

        return (IReadOnlyList<AlertEvent>?)fired ?? [];
    }

    private static bool IsBreaching(Descriptor descriptor, RuleSetting rule, double reading, AlertSample sample)
    {
        // Charging is not a low battery however low the number is, so this one rule
        // carries a condition beyond its threshold. Recovery deliberately does not:
        // see IsRecovered.
        if (descriptor.Kind == AlertKind.Battery && sample.OnMains) return false;

        return descriptor.Direction == Direction.AboveIsBad
            ? reading >= rule.Threshold
            : reading <= rule.Threshold;
    }

    /// <summary>
    /// Whether the reading has come back far enough to let the rule speak again.
    ///
    /// Note what is missing for the battery: the mains test. A machine latched at
    /// 18%, plugged in and charged to 60% has plainly recovered, and if recovery
    /// also required being on battery the rule would stay latched for the whole
    /// charge and then say nothing the next time the battery ran down.
    /// </summary>
    private static bool IsRecovered(Descriptor descriptor, RuleSetting rule, double reading) =>
        descriptor.Direction == Direction.AboveIsBad
            ? reading < rule.Threshold - descriptor.Margin
            : reading > rule.Threshold + descriptor.Margin;

    private static double? ValueFor(AlertKind kind, AlertSample sample) => kind switch
    {
        AlertKind.ProcessorLoad => sample.CpuPercent,
        AlertKind.Temperature => sample.TemperatureCelsius,
        AlertKind.Memory => sample.MemoryPercent,
        AlertKind.DiskSpace => sample.DiskFreeGigabytes,
        AlertKind.Battery => sample.BatteryPercent,
        _ => null,
    };

    /// <summary>
    /// The sentence the user actually reads. It says the reading, the threshold and
    /// how long it has been that way, because an alert that only says "high CPU"
    /// leaves them to go and find out what it meant.
    /// </summary>
    internal static string Describe(AlertKind kind, RuleSetting rule, double reading, AlertSample sample)
    {
        var how = Duration(rule.Sustain);
        var culture = CultureInfo.CurrentCulture;

        return kind switch
        {
            AlertKind.ProcessorLoad =>
                $"The processor has been above {rule.Threshold.ToString("0", culture)}% for {how}. It is at {reading.ToString("0", culture)}% now.",

            AlertKind.Temperature =>
                $"{sample.TemperatureSensor ?? "A sensor"} has been above {rule.Threshold.ToString("0", culture)} °C for {how}. It is at {reading.ToString("0", culture)} °C now.",

            AlertKind.Memory =>
                $"Memory has been above {rule.Threshold.ToString("0", culture)}% for {how}. It is {reading.ToString("0", culture)}% full now.",

            AlertKind.DiskSpace =>
                $"{sample.DiskName ?? "The system drive"} has {reading.ToString("0.0", culture)} GB free, and has been under {rule.Threshold.ToString("0", culture)} GB for {how}.",

            AlertKind.Battery =>
                $"The battery is at {reading.ToString("0", culture)}% and nothing is plugged in.",

            _ => string.Empty,
        };
    }

    /// <summary>"five minutes", "90 seconds" — written out, because this goes in a sentence.</summary>
    internal static string Duration(TimeSpan span)
    {
        var culture = CultureInfo.CurrentCulture;
        var seconds = (int)Math.Round(span.TotalSeconds);

        if (seconds < 60) return seconds.ToString(culture) + " seconds";

        // A whole number of minutes reads as minutes however few: the durations on
        // the settings page are set in minutes, so "for 60 seconds" would be the one
        // sentence in the module that did not match the control that produced it.
        if (seconds % 60 != 0 && seconds < 90) return seconds.ToString(culture) + " seconds";

        if (span.TotalMinutes < 90)
        {
            var minutes = (int)Math.Round(span.TotalMinutes);
            return minutes == 1 ? "a minute" : minutes.ToString(culture) + " minutes";
        }

        var hours = Math.Round(span.TotalHours, 1);
        return hours.ToString("0.#", culture) + " hours";
    }
}
