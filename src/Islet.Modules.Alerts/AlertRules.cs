// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using Islet.Core;

namespace Islet.Modules.Alerts;

/// <summary>The six things worth being told about.</summary>
public enum AlertKind
{
    ProcessorLoad = 0,
    Temperature = 1,
    Memory = 2,
    DiskSpace = 3,
    Battery = 4,

    /// <summary>
    /// The battery in a wireless mouse, keyboard, headset or controller — not this
    /// machine's own, which is <see cref="Battery"/>.
    ///
    /// The odd one out in every way that matters to the engine: there is not one
    /// reading but a list of them, the list changes as devices come and go, and the
    /// state has to be kept per device rather than per rule. See
    /// <see cref="AlertEngine"/>.
    /// </summary>
    AccessoryBattery = 5,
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

    /// <summary>
    /// 20% in an accessory, for two minutes.
    ///
    /// The same number as the machine's own battery and for the same reason: far
    /// enough ahead to do something about it. The duration means something different
    /// here, though. Windows does not read these levels live — it caches whatever the
    /// device last volunteered, which can be hours old — so two minutes is not
    /// filtering out a spike the way it does for processor load. There are no spikes.
    /// It is there to survive a single bad read while a device reconnects, which is
    /// the one way this reading goes wrong.
    /// </summary>
    public RuleSetting Accessory { get; set; } = new() { Enabled = true, Threshold = 20, SustainSeconds = 120 };

    /// <summary>
    /// Whether a paired phone counts as an accessory worth warning about. Off.
    ///
    /// A phone reports its level over Bluetooth exactly as a headset does, so it
    /// arrives through the same sensor and there is no technical reason to drop it.
    /// The reason is editorial: a phone is the one device in the list that already
    /// has an operating system of its own shouting about its battery, and an alert
    /// here would be the second warning about a thing the user is already holding.
    /// A mouse dying mid-sentence has nobody else to speak for it. On the machine
    /// this was built on a phone was the only accessory paired, so this switch is
    /// also the difference between the feature being useful and being a nuisance.
    /// </summary>
    public bool AccessoryIncludePhones { get; set; }

    public RuleSetting For(AlertKind kind) => kind switch
    {
        AlertKind.ProcessorLoad => Processor,
        AlertKind.Temperature => Temperature,
        AlertKind.Memory => Memory,
        AlertKind.DiskSpace => DiskSpace,
        AlertKind.Battery => Battery,
        AlertKind.AccessoryBattery => Accessory,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>True when every rule is switched off, so the module can stop sampling.</summary>
    public bool AllDisabled =>
        !Processor.Enabled && !Temperature.Enabled && !Memory.Enabled &&
        !DiskSpace.Enabled && !Battery.Enabled && !Accessory.Enabled;

    public static IReadOnlyList<AlertKind> AllKinds { get; } =
    [
        AlertKind.ProcessorLoad,
        AlertKind.Temperature,
        AlertKind.Memory,
        AlertKind.DiskSpace,
        AlertKind.Battery,
        AlertKind.AccessoryBattery,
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
    bool OnMains = true,
    IReadOnlyList<Accessory>? Accessories = null);

/// <summary>
/// Something that fired. Also what the history list holds.
/// </summary>
/// <param name="LogMessage">
/// What to write to the log instead of <paramref name="Message"/>, when the message
/// itself is not fit to keep.
///
/// Exactly one rule needs this and it is the accessory one: its message names the
/// device, the name is the user's own ("Sam's headphones"), and the log is a file on
/// disk that outlives the notification. The alert the user reads says the name; the
/// line in the log says the kind and the number and no more.
/// </param>
public sealed record AlertEvent(
    AlertKind Kind,
    DateTime At,
    double Value,
    string Title,
    string Message,
    string? LogMessage = null);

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
///
/// <para><b>Accessories.</b> The sixth rule does not fit the shape of the other five
/// and is handled beside them rather than inside them. There is a list of devices
/// instead of one reading, so the state is per device, keyed on an id that survives
/// the device being switched off. All three of the awkward cases fall out of that
/// one decision:
///
/// <list type="bullet">
/// <item><description><b>A device that disappears</b> is a device with no reading.
/// That breaks its streak, so it cannot fire while it is away, and it never counts
/// as recovery, so it stays latched — which is what stops a headset at 15% from
/// announcing itself again every time it is switched on.</description></item>
/// <item><description><b>Latches are not kept forever.</b> A device unseen for
/// <see cref="AccessoryForget"/> is forgotten entirely, so one that comes back a day
/// later and is still flat can say so. Under that, silence.</description></item>
/// <item><description><b>Time away is not time observed.</b> Continuity is measured
/// per device against <see cref="AccessoryMaxGap"/>, not against the sample stream,
/// because the sample stream can run perfectly while one device is absent from it.
/// Without that, a device seen at 15%, gone for an hour, and seen again at 15% would
/// have an hour-long "sustained" breach built out of two readings.</description></item>
/// </list></para>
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

    /// <summary>
    /// Longest gap between two sightings of one accessory that still counts as
    /// having watched it continuously.
    ///
    /// Five minutes, against sixty seconds for the sample stream, because accessories
    /// are swept once a minute rather than every tick — Windows caches these levels
    /// and refreshes them minutes to hours apart, so a faster sweep would read the
    /// same number again. Five minutes allows three missed sweeps before a streak is
    /// abandoned, which covers a slow tick without ever letting two readings an hour
    /// apart look like an hour of watching.
    /// </summary>
    public static TimeSpan AccessoryMaxGap { get; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long an accessory has to stay away before it is forgotten, latch and all.
    ///
    /// A day. The latch is what keeps a device that was switched off at 15% quiet
    /// when it is switched on again at 15%, so it has to outlast an afternoon in a
    /// bag — but it should not outlast everything, or a headset that was warned
    /// about last week and is flat again today would never be mentioned. A day is
    /// the point where "still the same episode" stops being a fair description.
    /// </summary>
    public static TimeSpan AccessoryForget { get; } = TimeSpan.FromHours(24);

    /// <summary>
    /// A ceiling on how many accessories are tracked at once, so that a machine that
    /// sees a parade of devices cannot grow this dictionary without bound. Far above
    /// any real desk; the least recently seen are dropped first.
    /// </summary>
    internal const int MaxTrackedAccessories = 64;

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

    /// <summary>
    /// The accessory rule's fixed facts. Kept out of <see cref="Descriptors"/> on
    /// purpose: that list drives a loop over one reading each, and this rule has a
    /// list of readings. Putting it there would mean a rule that quietly did nothing.
    ///
    /// Ten points of margin, as for the machine's own battery. These levels arrive in
    /// coarse steps — plenty of devices report in tens — so a smaller margin would be
    /// below the resolution of the thing being measured.
    /// </summary>
    internal static Descriptor AccessoryDescriptor { get; } =
        new(AlertKind.AccessoryBattery, Direction.BelowIsBad, 10, "Accessory battery is low");

    private sealed class RuleState
    {
        public DateTime? BreachingSince { get; set; }
        public DateTime? RecoveredSince { get; set; }
        public bool Latched { get; set; }

        /// <summary>Accessories only: when this device was last in a sweep.</summary>
        public DateTime? LastSeen { get; set; }
    }

    private readonly Dictionary<AlertKind, RuleState> _state = [];
    private readonly Dictionary<string, RuleState> _accessories = new(StringComparer.OrdinalIgnoreCase);
    private DateTime? _lastSampleAt;

    /// <summary>True while that rule has fired and has not yet re-armed. For tests and the UI.</summary>
    public bool IsLatched(AlertKind kind) => _state.TryGetValue(kind, out var s) && s.Latched;

    /// <summary>True while that accessory has fired and has not yet re-armed. For tests.</summary>
    internal bool IsAccessoryLatched(string id) =>
        _accessories.TryGetValue(id, out var s) && s.Latched;

    /// <summary>How many accessories the engine is holding state for. For tests.</summary>
    internal int TrackedAccessories => _accessories.Count;

    /// <summary>Forgets every streak and latch. Used when the module stops or the rules change shape.</summary>
    public void Reset()
    {
        _state.Clear();
        _accessories.Clear();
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

            var value = ValueFor(descriptor.Kind, sample);

            // Null on either side means "no reading", which Step treats as unknown.
            bool? breaching = null;
            bool? recovered = null;

            if (value is { } reading)
            {
                breaching = IsBreaching(descriptor, rule, reading, sample);
                recovered = IsRecovered(descriptor, rule, reading);
            }

            if (!Step(state, rule, sample.At, continuous, breaching, recovered)) continue;

            // Step only ever fires on a sample that had a reading.
            var fireValue = value!.Value;

            fired ??= [];
            fired.Add(new AlertEvent(
                descriptor.Kind,
                sample.At,
                fireValue,
                descriptor.Title,
                Describe(descriptor.Kind, rule, fireValue, sample)));
        }

        EvaluateAccessories(rules, sample, ref fired);

        return (IReadOnlyList<AlertEvent>?)fired ?? [];
    }

    /// <summary>
    /// One rule's state machine, for one sample. Returns true when it fired.
    ///
    /// Every rule goes through here, the five scalar ones and each accessory, which
    /// is the point: the latching, the sustain and the re-arm are written once. The
    /// caller decides what breaching and recovered mean for its rule — the battery's
    /// mains condition, an accessory's threshold — and passes null for both when
    /// there was no reading at all.
    /// </summary>
    private static bool Step(
        RuleState state,
        RuleSetting rule,
        DateTime at,
        bool continuous,
        bool? breaching,
        bool? recovered)
    {
        if (!continuous)
        {
            state.BreachingSince = null;
            state.RecoveredSince = null;
        }

        if (breaching is not { } isBreaching || recovered is not { } isRecovered)
        {
            // Unknown. Breaks the streak; proves nothing about recovery, so a
            // latched rule stays latched.
            state.BreachingSince = null;
            state.RecoveredSince = null;
            return false;
        }

        if (state.Latched)
        {
            state.BreachingSince = null;

            if (!isRecovered)
            {
                state.RecoveredSince = null;
                return false;
            }

            state.RecoveredSince ??= at;
            if (at - state.RecoveredSince >= ReArmSettle)
            {
                state.Latched = false;
                state.RecoveredSince = null;
            }

            return false;
        }

        state.RecoveredSince = null;

        if (!isBreaching)
        {
            state.BreachingSince = null;
            return false;
        }

        state.BreachingSince ??= at;
        if (at - state.BreachingSince < rule.Sustain) return false;

        state.Latched = true;
        state.BreachingSince = null;
        return true;
    }

    /// <summary>
    /// The accessory rule: one pass over whatever the sweep found, plus one pass
    /// over the devices it did not find.
    /// </summary>
    private void EvaluateAccessories(RuleSet rules, AlertSample sample, ref List<AlertEvent>? fired)
    {
        var rule = rules.Accessory;

        if (!rule.Enabled)
        {
            _accessories.Clear();
            return;
        }

        // Null is not an empty list. Null means no sweep happened on this tick —
        // accessories are read once a minute, not every tick — and says nothing
        // about any device. An empty list means a sweep happened and found nothing,
        // which does say something: every device it was watching has gone.
        if (sample.Accessories is not { } accessories) return;

        // Before anything is seen, not after. A device that comes back after a day
        // away has its old state dropped here, which is what lets it be reported
        // again; if this ran at the end of the pass its LastSeen would already have
        // been refreshed by the loop below and it would never be stale.
        ForgetStale(sample.At);

        HashSet<string>? seen = null;

        foreach (var accessory in accessories)
        {
            if (string.IsNullOrEmpty(accessory.Id)) continue;
            if (accessory.Kind == AccessoryKind.Phone && !rules.AccessoryIncludePhones) continue;

            (seen ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(accessory.Id);

            if (!_accessories.TryGetValue(accessory.Id, out var state))
            {
                state = new RuleState();
                _accessories[accessory.Id] = state;
            }

            // Per device, not per sample: see AccessoryMaxGap.
            var continuous = state.LastSeen is { } last &&
                             (sample.At - last).Duration() <= AccessoryMaxGap;
            state.LastSeen = sample.At;

            bool? breaching = null;
            bool? recovered = null;

            if (accessory.Percent is { } percent)
            {
                breaching = percent <= rule.Threshold;
                recovered = percent > rule.Threshold + AccessoryDescriptor.Margin;
            }

            if (!Step(state, rule, sample.At, continuous, breaching, recovered)) continue;

            fired ??= [];
            fired.Add(DescribeAccessory(rule, accessory, sample.At));
        }

        // Everything the sweep did not see is a device with no reading: streak
        // broken, latch kept, and after a day forgotten altogether.
        foreach (var (id, state) in _accessories)
        {
            if (seen is not null && seen.Contains(id)) continue;
            Step(state, rule, sample.At, continuous: false, breaching: null, recovered: null);
        }

        TrimToCap();
    }

    /// <summary>Drops accessories unseen for longer than <see cref="AccessoryForget"/>.</summary>
    private void ForgetStale(DateTime at)
    {
        List<string>? stale = null;

        foreach (var (id, state) in _accessories)
        {
            if (state.LastSeen is { } seen && (at - seen).Duration() <= AccessoryForget) continue;
            (stale ??= []).Add(id);
        }

        if (stale is null) return;
        foreach (var id in stale) _accessories.Remove(id);
    }

    /// <summary>
    /// Keeps the dictionary under <see cref="MaxTrackedAccessories"/> by dropping
    /// the longest absent first.
    /// </summary>
    private void TrimToCap()
    {
        while (_accessories.Count > MaxTrackedAccessories)
        {
            string? oldestId = null;
            DateTime? oldest = null;

            foreach (var (id, state) in _accessories)
            {
                if (oldest is not null && state.LastSeen >= oldest) continue;
                oldest = state.LastSeen;
                oldestId = id;
            }

            if (oldestId is null) break;
            _accessories.Remove(oldestId);
        }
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

    /// <summary>
    /// The alert for one accessory — and, separately, the line about it that is safe
    /// to write down.
    ///
    /// The notification names the device, because "an accessory is low" would leave
    /// the user to go and work out which one. The log line does not, because the name
    /// is the user's own and the log is a file that outlives the notification by
    /// weeks. The kind and the number are enough to debug with.
    /// </summary>
    internal static AlertEvent DescribeAccessory(RuleSetting rule, Accessory accessory, DateTime at)
    {
        var culture = CultureInfo.CurrentCulture;
        var percent = accessory.Percent ?? 0;
        var reading = percent.ToString(culture);
        var threshold = rule.Threshold.ToString("0", culture);
        var label = AccessoryBattery.LabelFor(accessory.Kind);

        return new AlertEvent(
            AlertKind.AccessoryBattery,
            at,
            percent,
            // "Mouse battery is low", and "Accessory battery is low" when Windows
            // would not say what the thing is.
            $"{label} battery is low",
            $"{accessory.Name} is down to {reading}%. It has been at or below {threshold}% for {Duration(rule.Sustain)}.",
            LogMessage: $"{label.ToLowerInvariant()} battery at {reading}% (device name withheld)");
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
