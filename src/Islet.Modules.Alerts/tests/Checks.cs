// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Globalization;
using System.Text;
using Islet.Core;
using Islet.Modules.Alerts;

namespace Islet.Modules.Alerts.Tests;

/// <summary>
/// Headless checks for the alerts rule engine.
///
/// The engine is the part most worth checking and the part most likely to be subtly
/// wrong: it is the difference between a module that tells you the disk is full and
/// one that tells you sixty times a minute. It is also pure logic over a clock it is
/// handed, so all of it can be checked by feeding a sequence of readings through a
/// synthetic clock — no sensor, no GPU, no battery, and no waiting five real minutes
/// for a rule to mature.
///
/// What is checked, in order of how much it matters:
///
///   1. A spike is ignored. The one failure that would get the module switched off.
///   2. A sustained breach fires once, at the right moment.
///   3. It does not fire again while the condition holds — however long it holds.
///   4. Re-arming needs a real recovery, held for the settle period.
///   5. An ordinary evening of gaming produces no alerts at the shipped defaults.
///
/// Run with run-checks.ps1, or `dotnet run --project tests`.
/// </summary>
internal static class Checks
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        SpikeChecks();
        SustainChecks();
        ReArmChecks();
        UnknownReadingChecks();
        SampleGapChecks();
        DisabledRuleChecks();
        DirectionChecks();
        BatteryChecks();
        AccessoryChecks();
        IndependenceChecks();
        DefaultsChecks();
        RealWorldTraceChecks();
        MessageChecks();
        OptionsChecks();
        HistoryChecks();

        Console.WriteLine();
        Console.WriteLine(_failed == 0
            ? $"All {_passed} checks passed."
            : $"{_passed} passed, {_failed} FAILED.");

        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------
    // The driver: a clock, a rule set, and whatever fired along the way.
    // ------------------------------------------------------------------

    private sealed class Driver
    {
        private readonly AlertEngine _engine = new();
        private readonly List<AlertEvent> _fired = [];

        public RuleSet Rules { get; init; } = Quiet();

        /// <summary>The module's own sampling interval, so the checks exercise what ships.</summary>
        public TimeSpan Step { get; set; } = TimeSpan.FromSeconds(5);

        public DateTime Now { get; set; } = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        public List<AlertEvent> Fired => _fired;

        public int Count(AlertKind kind) => _fired.Count(a => a.Kind == kind);

        public bool IsLatched(AlertKind kind) => _engine.IsLatched(kind);

        public bool IsAccessoryLatched(string id) => _engine.IsAccessoryLatched(id);

        public int TrackedAccessories => _engine.TrackedAccessories;

        /// <summary>One sample at the current time, then the clock moves on by one step.</summary>
        public void Tick(AlertSample sample)
        {
            _fired.AddRange(_engine.Evaluate(Rules, sample with { At = Now }));
            Now += Step;
        }

        /// <summary>The same reading for a while. The bread and butter of every check here.</summary>
        public void Hold(TimeSpan duration, AlertSample sample)
        {
            var until = Now + duration;
            while (Now < until) Tick(sample);
        }

        /// <summary>A reading that changes with time — a warm-up curve, a draining battery.</summary>
        public void Ramp(TimeSpan duration, Func<TimeSpan, AlertSample> shape)
        {
            var start = Now;
            var until = Now + duration;
            while (Now < until) Tick(shape(Now - start));
        }

        /// <summary>Time passing with nobody watching: sleep, hibernation, a stalled timer.</summary>
        public void Blackout(TimeSpan gap) => Now += gap;
    }

    /// <summary>A rule set with everything off, so each check can switch on only its own rule.</summary>
    private static RuleSet Quiet()
    {
        var rules = new RuleSet();
        foreach (var kind in RuleSet.AllKinds) rules.For(kind).Enabled = false;
        return rules;
    }

    private static AlertSample Cpu(double percent) => new(default, CpuPercent: percent);

    private static AlertSample Temp(double celsius, string sensor = "GPU") =>
        new(default, TemperatureCelsius: celsius, TemperatureSensor: sensor);

    private static AlertSample Mem(double percent) => new(default, MemoryPercent: percent);

    private static AlertSample Disk(double freeGb) =>
        new(default, DiskFreeGigabytes: freeGb, DiskName: "C:");

    private static AlertSample Battery(double percent, bool onMains) =>
        new(default, BatteryPercent: percent, OnMains: onMains);

    // ------------------------------------------------------------------
    // Accessories
    // ------------------------------------------------------------------

    private const string MouseId = "mouse-1";
    private const string PadId = "pad-1";

    private static Accessory Mouse(int? percent, string id = MouseId) =>
        new(id, "Wireless Mouse", AccessoryKind.Mouse, percent);

    private static Accessory Pad(int? percent, string id = PadId) =>
        new(id, "Game Controller", AccessoryKind.Controller, percent);

    private static Accessory Phone(int? percent, string id = "phone-1") =>
        new(id, "A Phone", AccessoryKind.Phone, percent);

    /// <summary>A tick carrying a sweep.</summary>
    private static AlertSample Seen(params Accessory[] devices) =>
        new(default, Accessories: devices);

    /// <summary>A tick carrying no sweep at all — eleven ticks in twelve, as shipped.</summary>
    private static AlertSample NotSwept() => new(default);

    /// <summary>A driver with only the accessory rule armed, at the shipped defaults.</summary>
    private static Driver AccessoryDriver()
    {
        var driver = new Driver();
        driver.Rules.Accessory.Enabled = true;
        driver.Rules.Accessory.Threshold = 20;
        driver.Rules.Accessory.SustainSeconds = 120;
        return driver;
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The one that matters most. A machine that pins the processor for a second
    /// while something launches is a machine working normally, and a module that
    /// says so is a module nobody keeps switched on.
    /// </summary>
    private static void SpikeChecks()
    {
        Section("A spike is not an alert");

        var driver = new Driver();
        driver.Rules.Processor.Enabled = true;
        driver.Rules.Processor.Threshold = 90;
        driver.Rules.Processor.SustainSeconds = 300;

        driver.Hold(TimeSpan.FromMinutes(10), Cpu(15));
        driver.Tick(Cpu(100));
        driver.Hold(TimeSpan.FromMinutes(10), Cpu(15));

        Eq("one second at 100% fires nothing", 0, driver.Count(AlertKind.ProcessorLoad));

        // Four and a half minutes of a five-minute rule, which is the nastier case:
        // nearly sustained is still not sustained.
        driver.Hold(TimeSpan.FromMinutes(4.5), Cpu(100));
        driver.Tick(Cpu(40));
        Eq("four and a half minutes of a five-minute rule fires nothing",
            0, driver.Count(AlertKind.ProcessorLoad));

        // A single dip resets the whole streak, so a nearly-complete run plus a
        // nearly-complete run is not one complete run.
        driver.Hold(TimeSpan.FromMinutes(4.5), Cpu(100));
        Eq("two near-misses do not add up to a hit", 0, driver.Count(AlertKind.ProcessorLoad));

        // And a sawtooth — busy, idle, busy, idle — never gets there either.
        var saw = new Driver();
        saw.Rules.Processor.Enabled = true;
        saw.Rules.Processor.Threshold = 90;
        saw.Rules.Processor.SustainSeconds = 300;

        for (var i = 0; i < 200; i++)
        {
            saw.Hold(TimeSpan.FromMinutes(2), Cpu(100));
            saw.Hold(TimeSpan.FromSeconds(10), Cpu(30));
        }

        Eq("seven hours of two-minute bursts fire nothing", 0, saw.Count(AlertKind.ProcessorLoad));
    }

    private static void SustainChecks()
    {
        Section("A sustained breach fires, once");

        var driver = new Driver();
        driver.Rules.Processor.Enabled = true;
        driver.Rules.Processor.Threshold = 90;
        driver.Rules.Processor.SustainSeconds = 300;

        var start = driver.Now;
        driver.Hold(TimeSpan.FromMinutes(20), Cpu(97));

        Eq("twenty minutes at 97% fires exactly once", 1, driver.Count(AlertKind.ProcessorLoad));

        var alert = driver.Fired[0];
        Check("it fires at the end of the sustain period, not the start",
            alert.At - start >= TimeSpan.FromMinutes(5) &&
            alert.At - start < TimeSpan.FromMinutes(5) + driver.Step,
            (alert.At - start).ToString());

        Check("the alert carries the reading", Math.Abs(alert.Value - 97) < 0.001,
            alert.Value.ToString(CultureInfo.InvariantCulture));
        Check("the rule is latched afterwards", driver.IsLatched(AlertKind.ProcessorLoad));

        // The headline case for latching: the disk does not empty itself, and a
        // notification every five seconds until it does would be worse than silence.
        var disk = new Driver();
        disk.Rules.DiskSpace.Enabled = true;
        disk.Rules.DiskSpace.Threshold = 10;
        disk.Rules.DiskSpace.SustainSeconds = 600;

        disk.Hold(TimeSpan.FromHours(12), Disk(3));
        Eq("twelve hours on a full disk is one alert, not thousands",
            1, disk.Count(AlertKind.DiskSpace));

        // A reading that gets worse is still the same episode.
        var worse = new Driver();
        worse.Rules.Memory.Enabled = true;
        worse.Rules.Memory.Threshold = 90;
        worse.Rules.Memory.SustainSeconds = 300;

        worse.Hold(TimeSpan.FromMinutes(10), Mem(91));
        worse.Hold(TimeSpan.FromMinutes(10), Mem(96));
        worse.Hold(TimeSpan.FromMinutes(10), Mem(99));
        Eq("getting worse does not fire again", 1, worse.Count(AlertKind.Memory));
    }

    private static void ReArmChecks()
    {
        Section("Re-arming");

        // Threshold 90, margin 10: recovery means getting back under 80 and staying
        // there for a minute.
        var driver = new Driver();
        driver.Rules.Processor.Enabled = true;
        driver.Rules.Processor.Threshold = 90;
        driver.Rules.Processor.SustainSeconds = 300;

        driver.Hold(TimeSpan.FromMinutes(10), Cpu(97));
        Eq("first episode fires", 1, driver.Count(AlertKind.ProcessorLoad));

        // Just under the threshold is not a recovery. This is the case that makes a
        // naive implementation chatter: 89, 91, 89, 91 would re-arm and re-fire on
        // its own noise.
        for (var i = 0; i < 50; i++)
        {
            driver.Hold(TimeSpan.FromMinutes(2), Cpu(85));
            driver.Hold(TimeSpan.FromMinutes(6), Cpu(95));
        }

        Eq("flapping either side of the threshold does not re-fire",
            1, driver.Count(AlertKind.ProcessorLoad));
        Check("still latched after the flapping", driver.IsLatched(AlertKind.ProcessorLoad));

        // Past the margin, but not for long enough.
        driver.Hold(TimeSpan.FromSeconds(30), Cpu(20));
        Check("a brief recovery does not re-arm", driver.IsLatched(AlertKind.ProcessorLoad));

        driver.Hold(TimeSpan.FromMinutes(5), Cpu(95));
        Eq("and so the next breach is still silent", 1, driver.Count(AlertKind.ProcessorLoad));

        // A real recovery, held.
        driver.Hold(TimeSpan.FromMinutes(5), Cpu(20));
        Check("a recovery past the margin, held for the settle period, re-arms",
            !driver.IsLatched(AlertKind.ProcessorLoad));

        var before = driver.Now;
        driver.Hold(TimeSpan.FromMinutes(10), Cpu(95));
        Eq("a genuine second episode is reported", 2, driver.Count(AlertKind.ProcessorLoad));
        Check("and it waits out the sustain period again",
            driver.Fired[1].At - before >= TimeSpan.FromMinutes(5));

        // The floor on how often one rule can ever interrupt someone: it cannot
        // speak twice inside the settle period plus its own sustain period.
        var gap = driver.Fired[1].At - driver.Fired[0].At;
        Check("two alerts from one rule are at least settle + sustain apart",
            gap >= AlertEngine.ReArmSettle + TimeSpan.FromMinutes(5), gap.ToString());
    }

    private static void UnknownReadingChecks()
    {
        Section("A missing reading");

        // Null is not zero and not a reading. It breaks the streak...
        var driver = new Driver();
        driver.Rules.Temperature.Enabled = true;
        driver.Rules.Temperature.Threshold = 93;
        driver.Rules.Temperature.SustainSeconds = 180;

        driver.Hold(TimeSpan.FromMinutes(2.5), Temp(99));
        driver.Tick(new AlertSample(default));
        driver.Hold(TimeSpan.FromMinutes(2.5), Temp(99));
        Eq("a gap in the sensor restarts the streak", 0, driver.Count(AlertKind.Temperature));

        driver.Hold(TimeSpan.FromMinutes(5), Temp(99));
        Eq("and a complete run afterwards still fires", 1, driver.Count(AlertKind.Temperature));

        // ...but it proves nothing about recovery, so it must not re-arm anything.
        driver.Hold(TimeSpan.FromHours(2), new AlertSample(default));
        Check("a sensor that stopped answering does not re-arm the rule",
            driver.IsLatched(AlertKind.Temperature));

        driver.Hold(TimeSpan.FromMinutes(10), Temp(99));
        Eq("so the rule is still quiet when the sensor comes back hot",
            1, driver.Count(AlertKind.Temperature));

        // A disk rule on a machine whose drive will not answer should also be silent
        // rather than treating "unknown" as "zero bytes free".
        var quiet = new Driver();
        quiet.Rules.DiskSpace.Enabled = true;

        quiet.Hold(TimeSpan.FromHours(4), new AlertSample(default));
        Eq("an absent sensor is never a reading of zero", 0, quiet.Count(AlertKind.DiskSpace));
    }

    private static void SampleGapChecks()
    {
        Section("Time we were not watching");

        // The machine slept with the processor busy. One sample on either side of a
        // two-hour gap is not two hours of evidence.
        var driver = new Driver();
        driver.Rules.Processor.Enabled = true;
        driver.Rules.Processor.Threshold = 90;
        driver.Rules.Processor.SustainSeconds = 300;

        driver.Tick(Cpu(100));
        driver.Blackout(TimeSpan.FromHours(2));
        driver.Tick(Cpu(100));
        Eq("a sleep does not turn two samples into two hours of breach",
            0, driver.Count(AlertKind.ProcessorLoad));

        driver.Hold(TimeSpan.FromMinutes(6), Cpu(100));
        Eq("and the streak starts again from the wake", 1, driver.Count(AlertKind.ProcessorLoad));

        // The clock being put back has the same shape and the same answer.
        var back = new Driver();
        back.Rules.Memory.Enabled = true;
        back.Rules.Memory.Threshold = 90;
        back.Rules.Memory.SustainSeconds = 300;

        back.Hold(TimeSpan.FromMinutes(4), Mem(95));
        back.Now -= TimeSpan.FromHours(1);
        back.Hold(TimeSpan.FromMinutes(4), Mem(95));
        Eq("the clock going backwards does not fire anything", 0, back.Count(AlertKind.Memory));
    }

    private static void DisabledRuleChecks()
    {
        Section("Switched-off rules");

        var driver = new Driver();
        driver.Hold(TimeSpan.FromHours(6), new AlertSample(
            default, CpuPercent: 100, MemoryPercent: 100, TemperatureCelsius: 110,
            DiskFreeGigabytes: 0.1, BatteryPercent: 1, OnMains: false));

        Eq("everything switched off says nothing at all", 0, driver.Fired.Count);
        Check("a rule set with nothing on reports itself as such", new Driver().Rules.AllDisabled);
        Check("the shipped defaults are not all off", !new RuleSet().AllDisabled);

        // Switching a rule on starts a fresh streak rather than resuming one that
        // accumulated while nobody was listening.
        var late = new Driver();
        late.Rules.Processor.Threshold = 90;
        late.Rules.Processor.SustainSeconds = 300;

        late.Hold(TimeSpan.FromHours(1), Cpu(100));
        late.Rules.Processor.Enabled = true;
        late.Hold(TimeSpan.FromMinutes(4), Cpu(100));
        Eq("switching a rule on does not inherit an old streak", 0, late.Count(AlertKind.ProcessorLoad));

        late.Hold(TimeSpan.FromMinutes(2), Cpu(100));
        Eq("it fires on its own five minutes", 1, late.Count(AlertKind.ProcessorLoad));

        // And switching one off clears its latch, so it is not left stuck.
        late.Rules.Processor.Enabled = false;
        late.Tick(Cpu(5));
        Check("switching a rule off clears its latch", !late.IsLatched(AlertKind.ProcessorLoad));
    }

    private static void DirectionChecks()
    {
        Section("Which way is bad");

        // Disk and battery are the two rules where low is the problem. Getting the
        // comparison the wrong way round would be a module that congratulates you on
        // a full disk and panics about an empty one.
        var driver = new Driver();
        driver.Rules.DiskSpace.Enabled = true;
        driver.Rules.DiskSpace.Threshold = 10;
        driver.Rules.DiskSpace.SustainSeconds = 600;

        driver.Hold(TimeSpan.FromHours(3), Disk(400));
        Eq("plenty of free space is never an alert", 0, driver.Count(AlertKind.DiskSpace));

        driver.Hold(TimeSpan.FromMinutes(15), Disk(6));
        Eq("running out of space is", 1, driver.Count(AlertKind.DiskSpace));

        // Margin 5 GB: freeing up to 12 GB is not enough to re-arm, 20 GB is.
        driver.Hold(TimeSpan.FromMinutes(10), Disk(12));
        Check("freeing a little does not re-arm the disk rule", driver.IsLatched(AlertKind.DiskSpace));

        driver.Hold(TimeSpan.FromMinutes(10), Disk(20));
        Check("freeing enough does", !driver.IsLatched(AlertKind.DiskSpace));

        // Exactly on the threshold counts as breaching, on both directions.
        var edge = new Driver();
        edge.Rules.DiskSpace.Enabled = true;
        edge.Rules.DiskSpace.Threshold = 10;
        edge.Rules.DiskSpace.SustainSeconds = 60;

        edge.Hold(TimeSpan.FromMinutes(5), Disk(10));
        Eq("exactly at the threshold is a breach for a below-is-bad rule",
            1, edge.Count(AlertKind.DiskSpace));

        var high = new Driver();
        high.Rules.Memory.Enabled = true;
        high.Rules.Memory.Threshold = 90;
        high.Rules.Memory.SustainSeconds = 60;

        high.Hold(TimeSpan.FromMinutes(5), Mem(90));
        Eq("exactly at the threshold is a breach for an above-is-bad rule",
            1, high.Count(AlertKind.Memory));
    }

    private static void BatteryChecks()
    {
        Section("Battery");

        var driver = new Driver();
        driver.Rules.Battery.Enabled = true;
        driver.Rules.Battery.Threshold = 20;
        driver.Rules.Battery.SustainSeconds = 120;

        // Plugged in at 5% is a machine that is fine, whatever the number says.
        driver.Hold(TimeSpan.FromHours(2), Battery(5, onMains: true));
        Eq("a low battery on mains is not an alert", 0, driver.Count(AlertKind.Battery));

        driver.Hold(TimeSpan.FromMinutes(5), Battery(18, onMains: false));
        Eq("a low battery on battery is", 1, driver.Count(AlertKind.Battery));

        // Draining further is the same episode.
        driver.Ramp(TimeSpan.FromMinutes(30), elapsed =>
            Battery(18 - elapsed.TotalMinutes / 3, onMains: false));
        Eq("draining further does not fire again", 1, driver.Count(AlertKind.Battery));

        // Plugged in and charged past the margin: that is a recovery even though the
        // machine is on mains, which is the whole reason recovery ignores the plug.
        driver.Hold(TimeSpan.FromMinutes(10), Battery(60, onMains: true));
        Check("charging past the margin re-arms the rule", !driver.IsLatched(AlertKind.Battery));

        driver.Hold(TimeSpan.FromMinutes(5), Battery(15, onMains: false));
        Eq("so the next time it runs down, it says so", 2, driver.Count(AlertKind.Battery));

        // A desktop reports no battery at all, which must stay silent rather than
        // reading as nought per cent.
        var desktop = new Driver();
        desktop.Rules.Battery.Enabled = true;

        desktop.Hold(TimeSpan.FromHours(8), new AlertSample(default, OnMains: true));
        Eq("a machine with no battery is never low on battery", 0, desktop.Count(AlertKind.Battery));
    }

    private static void IndependenceChecks()
    {
        Section("Rules do not interfere");

        var driver = new Driver();
        foreach (var kind in RuleSet.AllKinds) driver.Rules.For(kind).Enabled = true;
        driver.Rules.Processor.SustainSeconds = 60;
        driver.Rules.Memory.SustainSeconds = 60;

        // Processor pegged, memory fine, everything else quiet.
        driver.Hold(TimeSpan.FromMinutes(5), new AlertSample(
            default, CpuPercent: 99, MemoryPercent: 40, TemperatureCelsius: 55,
            DiskFreeGigabytes: 300, BatteryPercent: 90, OnMains: true));

        Eq("the busy rule fires", 1, driver.Count(AlertKind.ProcessorLoad));
        Eq("and nothing else does", 1, driver.Fired.Count);
        Check("the other rules are not latched by it", !driver.IsLatched(AlertKind.Memory));

        // Now memory as well: a latched processor must not silence it.
        driver.Hold(TimeSpan.FromMinutes(5), new AlertSample(
            default, CpuPercent: 99, MemoryPercent: 97, TemperatureCelsius: 55,
            DiskFreeGigabytes: 300, BatteryPercent: 90, OnMains: true));

        Eq("a second rule fires on its own account", 1, driver.Count(AlertKind.Memory));
        Eq("and the first one still does not repeat", 1, driver.Count(AlertKind.ProcessorLoad));

        // Two rules breaching together both report, in one pass.
        var both = new Driver();
        both.Rules.Processor.Enabled = true;
        both.Rules.Processor.SustainSeconds = 60;
        both.Rules.Memory.Enabled = true;
        both.Rules.Memory.SustainSeconds = 60;

        both.Hold(TimeSpan.FromMinutes(5), new AlertSample(
            default, CpuPercent: 99, MemoryPercent: 99));
        Eq("two rules breaching together both report", 2, both.Fired.Count);
    }

    private static void DefaultsChecks()
    {
        Section("The shipped defaults");

        var rules = new RuleSet();

        // Pinned deliberately. These numbers are a judgement about this hardware and
        // changing one should be a decision somebody made, not a drift nobody noticed.
        Eq("processor threshold", 90, (int)rules.Processor.Threshold);
        Eq("processor duration is five minutes", 300, rules.Processor.SustainSeconds);
        Eq("temperature threshold is above ordinary gaming", 93, (int)rules.Temperature.Threshold);
        Eq("temperature duration is three minutes", 180, rules.Temperature.SustainSeconds);
        Eq("memory threshold", 90, (int)rules.Memory.Threshold);
        Eq("memory duration is five minutes", 300, rules.Memory.SustainSeconds);
        Eq("disk threshold is ten gigabytes", 10, (int)rules.DiskSpace.Threshold);
        Eq("battery threshold is twenty per cent", 20, (int)rules.Battery.Threshold);

        foreach (var kind in RuleSet.AllKinds)
        {
            var rule = rules.For(kind);
            Check($"{kind} has a duration of at least two minutes", rule.SustainSeconds >= 120,
                rule.SustainSeconds.ToString(CultureInfo.InvariantCulture));
        }

        // The module is off on a fresh install, and that is a deliberate choice: a
        // notification is an interruption nobody has agreed to yet.
        Check("the module ships switched off", !new AlertsModule().EnabledByDefault);
    }

    /// <summary>
    /// Traces that look like this machine actually being used. Every one of these
    /// must be silent: a module that fires during an ordinary evening is a module
    /// that gets switched off, and then it is not there for the night that matters.
    /// </summary>
    private static void RealWorldTraceChecks()
    {
        Section("An ordinary day fires nothing");

        var rules = new RuleSet();

        // Two hours of gaming. The GPU climbs out of the fifties, settles in the
        // mid-eighties, and spikes to 89 — which on this card is a normal evening.
        var gaming = new Driver { Rules = rules };
        gaming.Ramp(TimeSpan.FromMinutes(5), elapsed =>
            Temp(52 + elapsed.TotalMinutes * 6.4));
        gaming.Ramp(TimeSpan.FromHours(2), elapsed =>
            Temp(84 + 5 * Math.Sin(elapsed.TotalSeconds / 40.0)));

        Eq("two hours of gaming in the mid-eighties fires nothing",
            0, gaming.Count(AlertKind.Temperature));

        // A build: the processor pegged for three minutes, memory climbing, then both
        // falling back. The most common thing this machine does.
        var build = new Driver { Rules = new RuleSet() };
        build.Hold(TimeSpan.FromMinutes(3), new AlertSample(
            default, CpuPercent: 100, MemoryPercent: 78, TemperatureCelsius: 76,
            DiskFreeGigabytes: 180, BatteryPercent: 100, OnMains: true));
        build.Hold(TimeSpan.FromMinutes(20), new AlertSample(
            default, CpuPercent: 12, MemoryPercent: 61, TemperatureCelsius: 58,
            DiskFreeGigabytes: 180, BatteryPercent: 100, OnMains: true));

        Eq("a three-minute build fires nothing", 0, build.Fired.Count);

        // An afternoon on battery, draining normally from 95% to 24%. The battery
        // rule must not fire until it actually gets low.
        var unplugged = new Driver { Rules = new RuleSet() };
        unplugged.Ramp(TimeSpan.FromHours(4), elapsed => new AlertSample(
            default,
            CpuPercent: 20 + 15 * Math.Sin(elapsed.TotalSeconds / 90.0),
            MemoryPercent: 64,
            TemperatureCelsius: 61,
            DiskFreeGigabytes: 180,
            BatteryPercent: 95 - elapsed.TotalHours * 17.75,
            OnMains: false));

        Eq("four hours on battery down to 24% fires nothing", 0, unplugged.Fired.Count);

        // And the night it matters: the same laptop left running something heavy,
        // hot and unplugged. This one must not be silent.
        var trouble = new Driver { Rules = new RuleSet() };
        trouble.Hold(TimeSpan.FromMinutes(30), new AlertSample(
            default, CpuPercent: 99, MemoryPercent: 96, TemperatureCelsius: 97,
            DiskFreeGigabytes: 2, BatteryPercent: 11, OnMains: false,
            // A flat mouse on the same bad night, so that "every rule" means every
            // rule. Not a phone: those are off by default and would fire nothing.
            Accessories: [new Accessory("mouse", "Wireless Mouse", AccessoryKind.Mouse, 4)]));

        Eq("a machine in real trouble reports every rule once", 6, trouble.Fired.Count);
        foreach (var kind in RuleSet.AllKinds)
            Eq($"{kind} reported exactly once", 1, trouble.Count(kind));
    }

    private static void MessageChecks()
    {
        Section("What the notification says");

        var driver = new Driver();
        driver.Rules.Temperature.Enabled = true;
        driver.Rules.Temperature.Threshold = 93;
        driver.Rules.Temperature.SustainSeconds = 180;

        driver.Hold(TimeSpan.FromMinutes(5), Temp(97, "NVIDIA GeForce RTX 2050"));

        var alert = driver.Fired[0];
        Check("the sensor is named", alert.Message.Contains("RTX 2050", StringComparison.Ordinal), alert.Message);
        Check("the reading is in it", alert.Message.Contains("97", StringComparison.Ordinal), alert.Message);
        Check("the threshold is in it", alert.Message.Contains("93", StringComparison.Ordinal), alert.Message);
        Check("how long it lasted is in it", alert.Message.Contains("3 minutes", StringComparison.Ordinal), alert.Message);
        Check("the title is short enough for a notification", alert.Title.Length <= 40, alert.Title);

        var disk = new Driver();
        disk.Rules.DiskSpace.Enabled = true;
        disk.Rules.DiskSpace.Threshold = 10;
        disk.Rules.DiskSpace.SustainSeconds = 60;

        disk.Hold(TimeSpan.FromMinutes(5), Disk(3.4));
        Check("the drive is named", disk.Fired[0].Message.Contains("C:", StringComparison.Ordinal),
            disk.Fired[0].Message);

        Eq("a minute reads as a minute", "a minute", AlertEngine.Duration(TimeSpan.FromMinutes(1)));
        Eq("five minutes", "5 minutes", AlertEngine.Duration(TimeSpan.FromMinutes(5)));
        Eq("thirty seconds", "30 seconds", AlertEngine.Duration(TimeSpan.FromSeconds(30)));
        Eq("an odd number of seconds stays in seconds", "75 seconds",
            AlertEngine.Duration(TimeSpan.FromSeconds(75)));
        Eq("two hours", "2 hours", AlertEngine.Duration(TimeSpan.FromHours(2)));
    }

    private static void OptionsChecks()
    {
        Section("Settings file");

        var options = new AlertOptions();
        options.Rules.Processor.Threshold = 77;
        options.Rules.Processor.SustainSeconds = 420;
        options.Rules.Battery.Enabled = false;
        options.SampleSeconds = 7;

        var json = System.Text.Json.JsonSerializer.Serialize(options);
        var back = System.Text.Json.JsonSerializer.Deserialize<AlertOptions>(json);

        Check("options round-trip", back is not null);
        Eq("threshold survives", 77, (int)back!.Rules.Processor.Threshold);
        Eq("duration survives", 420, back.Rules.Processor.SustainSeconds);
        Check("a switched-off rule survives", !back.Rules.Battery.Enabled);
        Eq("the sample interval survives", 7, back.SampleSeconds);

        Check("the settings file is beside the other modules'",
            string.Equals(System.IO.Path.GetDirectoryName(AlertOptions.FilePath), Log.Directory, StringComparison.OrdinalIgnoreCase),
            AlertOptions.FilePath);

        // A hand-edited file must not be able to produce a sampling busy loop, nor
        // an interval so long that every streak looks discontinuous.
        Check("the sample interval has a floor and a ceiling",
            AlertEngine.MaxSampleGap >= TimeSpan.FromSeconds(30));

        // A negative duration in a hand-edited file is a rule with no duration, not
        // a crash and not a rule that fires backwards.
        var odd = new RuleSetting { Enabled = true, Threshold = 90, SustainSeconds = -5 };
        var oddDriver = new Driver();
        oddDriver.Rules.Processor.Enabled = true;
        oddDriver.Rules.Processor.Threshold = odd.Threshold;
        oddDriver.Rules.Processor.SustainSeconds = odd.SustainSeconds;

        oddDriver.Hold(TimeSpan.FromMinutes(5), Cpu(95));
        Eq("a negative duration still fires only once", 1, oddDriver.Count(AlertKind.ProcessorLoad));
    }

    private static void HistoryChecks()
    {
        Section("History");

        var module = new AlertsModule();
        Eq("history starts empty", 0, module.History.Count);

        for (var i = 0; i < AlertsModule.HistoryLimit + 20; i++) module.SendTestAlert();

        Eq("history is bounded", AlertsModule.HistoryLimit, module.History.Count);
        Check("the bound is small enough to be free", AlertsModule.HistoryLimit <= 100);
        Check("newest first", module.History[0].At >= module.History[^1].At);
    }

    // ------------------------------------------------------------------

    /// <summary>
    /// The accessory rule, which is the only one in the engine that keeps state per
    /// device rather than per rule.
    ///
    /// Three of these checks exist because of one sentence in the brief: a device
    /// that is switched off must not fire anything, must not go on firing when it
    /// comes back, and must not be remembered for ever. They pull in opposite
    /// directions — the first two want the latch kept while the device is away, the
    /// third wants it dropped — and the engine resolves them with a forget window.
    /// </summary>
    private static void AccessoryChecks()
    {
        Section("Accessories");

        // --- the ordinary cases ----------------------------------------

        var healthy = AccessoryDriver();
        healthy.Hold(TimeSpan.FromHours(2), Seen(Mouse(80)));
        Eq("a mouse at 80% fires nothing", 0, healthy.Count(AlertKind.AccessoryBattery));

        var flat = AccessoryDriver();
        flat.Hold(TimeSpan.FromSeconds(115), Seen(Mouse(15)));
        Eq("under the threshold but not yet for long enough is silent",
            0, flat.Count(AlertKind.AccessoryBattery));

        flat.Hold(TimeSpan.FromSeconds(30), Seen(Mouse(15)));
        Eq("two minutes under the threshold fires once", 1, flat.Count(AlertKind.AccessoryBattery));

        flat.Hold(TimeSpan.FromHours(6), Seen(Mouse(15)));
        Eq("and says nothing more for the next six hours",
            1, flat.Count(AlertKind.AccessoryBattery));
        Check("the device is latched", flat.IsAccessoryLatched(MouseId));

        // At the shipped cadence rather than every tick: a sweep once a minute with
        // eleven bare ticks between, which is what the module actually does. A bare
        // tick must not be read as the device having gone.
        var cadence = AccessoryDriver();
        for (var i = 0; i < 12 * 4; i++) cadence.Tick(i % 12 == 0 ? Seen(Mouse(12)) : NotSwept());
        Eq("one sweep a minute still fires, exactly once", 1, cadence.Count(AlertKind.AccessoryBattery));

        // --- a level that is not reported ------------------------------

        var silent = AccessoryDriver();
        silent.Hold(TimeSpan.FromHours(3), Seen(Mouse(null)));
        Eq("a device that reports no level never fires", 0, silent.Count(AlertKind.AccessoryBattery));
        Check("and is not latched either", !silent.IsAccessoryLatched(MouseId));

        // The failure this is really guarding against: null read as zero. Zero is
        // the worst possible reading and would fire within two minutes.
        var nullNotZero = AccessoryDriver();
        nullNotZero.Rules.Accessory.Threshold = 1;
        nullNotZero.Hold(TimeSpan.FromHours(1), Seen(Mouse(null)));
        Eq("a missing level is not a reading of zero, even at a threshold of 1%",
            0, nullNotZero.Count(AlertKind.AccessoryBattery));

        // Zero itself is real, and must still fire.
        var reallyFlat = AccessoryDriver();
        reallyFlat.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(0)));
        Eq("a genuine zero per cent does fire", 1, reallyFlat.Count(AlertKind.AccessoryBattery));

        // --- switched off, out of range --------------------------------

        var vanishes = AccessoryDriver();
        vanishes.Hold(TimeSpan.FromSeconds(60), Seen(Mouse(15)));
        vanishes.Hold(TimeSpan.FromHours(3), Seen());
        Eq("a device that disappears mid-streak fires nothing",
            0, vanishes.Count(AlertKind.AccessoryBattery));

        // It comes back, still flat. The streak it was half-way through is gone, so
        // it has to earn the alert again from scratch — but it does earn it.
        vanishes.Hold(TimeSpan.FromSeconds(60), Seen(Mouse(15)));
        Eq("one minute back is not two minutes of history",
            0, vanishes.Count(AlertKind.AccessoryBattery));
        vanishes.Hold(TimeSpan.FromSeconds(70), Seen(Mouse(15)));
        Eq("a full two minutes after it returns does fire",
            1, vanishes.Count(AlertKind.AccessoryBattery));

        // The anti-spam requirement, stated plainly: a headset that was warned
        // about, switched off, and switched on again still flat must stay quiet.
        var flapping = AccessoryDriver();
        flapping.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        Eq("the first warning is given", 1, flapping.Count(AlertKind.AccessoryBattery));

        for (var i = 0; i < 10; i++)
        {
            flapping.Hold(TimeSpan.FromMinutes(2), Seen());
            flapping.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        }

        Eq("ten off-and-on cycles at the same level add nothing",
            1, flapping.Count(AlertKind.AccessoryBattery));
        Check("it is still latched after all that", flapping.IsAccessoryLatched(MouseId));

        // --- but not latched for ever ----------------------------------

        var nextWeek = AccessoryDriver();
        nextWeek.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        Eq("warned once", 1, nextWeek.Count(AlertKind.AccessoryBattery));

        nextWeek.Blackout(AlertEngine.AccessoryForget + TimeSpan.FromHours(1));
        nextWeek.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        Eq("a day later, a device still flat is worth saying again",
            2, nextWeek.Count(AlertKind.AccessoryBattery));

        // Just under the window, it is still the same episode.
        var sameDay = AccessoryDriver();
        sameDay.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        sameDay.Blackout(AlertEngine.AccessoryForget - TimeSpan.FromHours(1));
        sameDay.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        Eq("an hour inside the window is still the same episode",
            1, sameDay.Count(AlertKind.AccessoryBattery));

        // --- time away is not time observed ----------------------------

        // Seen once at 15%, gone for an hour, seen again at 15%. Two readings an
        // hour apart are not an hour of sustained observation.
        var sparse = AccessoryDriver();
        sparse.Tick(Seen(Mouse(15)));
        sparse.Blackout(TimeSpan.FromHours(1));
        sparse.Tick(Seen(Mouse(15)));
        Eq("two readings an hour apart do not make a sustained breach",
            0, sparse.Count(AlertKind.AccessoryBattery));

        // --- recovery --------------------------------------------------

        var charged = AccessoryDriver();
        charged.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        Eq("flat, and reported", 1, charged.Count(AlertKind.AccessoryBattery));

        charged.Hold(TimeSpan.FromSeconds(30), Seen(Mouse(90)));
        Check("a charge of thirty seconds has not re-armed it yet",
            charged.IsAccessoryLatched(MouseId));

        charged.Hold(TimeSpan.FromMinutes(2), Seen(Mouse(90)));
        Check("held past the settle period, it re-arms", !charged.IsAccessoryLatched(MouseId));

        charged.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        Eq("and the next time it runs down it is reported again",
            2, charged.Count(AlertKind.AccessoryBattery));

        // A reading just over the threshold is not a recovery: without the margin
        // a device sitting on 20/21/20/21 would re-arm and re-fire on its own noise.
        var onTheLine = AccessoryDriver();
        onTheLine.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(20)));
        onTheLine.Hold(TimeSpan.FromMinutes(10), Seen(Mouse(21)));
        Check("21% does not re-arm a rule latched at 20%", onTheLine.IsAccessoryLatched(MouseId));

        // --- no sweep is not an empty sweep ----------------------------

        // Two hours of ticks that carried no sweep say nothing about any device, so
        // nothing fires on them and nothing is forgotten because of them.
        var noSweep = AccessoryDriver();
        noSweep.Hold(TimeSpan.FromSeconds(60), Seen(Mouse(15)));
        noSweep.Hold(TimeSpan.FromHours(2), NotSwept());

        Eq("two hours of unswept ticks fire nothing", 0, noSweep.Count(AlertKind.AccessoryBattery));
        Eq("and the device is still tracked", 1, noSweep.TrackedAccessories);

        // The hours did pass, though, so the half-finished streak from before them
        // is not credited: the alert has to be earned again from scratch.
        noSweep.Hold(TimeSpan.FromSeconds(65), Seen(Mouse(15)));
        Eq("a minute back is not the two it needs", 0, noSweep.Count(AlertKind.AccessoryBattery));

        noSweep.Hold(TimeSpan.FromSeconds(70), Seen(Mouse(15)));
        Eq("a fresh two minutes fires", 1, noSweep.Count(AlertKind.AccessoryBattery));

        // --- phones ----------------------------------------------------

        var phone = AccessoryDriver();
        phone.Hold(TimeSpan.FromHours(2), Seen(Phone(5)));
        Eq("a phone at 5% is ignored by default", 0, phone.Count(AlertKind.AccessoryBattery));
        Eq("and is not even tracked", 0, phone.TrackedAccessories);

        var phoneOn = AccessoryDriver();
        phoneOn.Rules.AccessoryIncludePhones = true;
        phoneOn.Hold(TimeSpan.FromMinutes(5), Seen(Phone(5)));
        Eq("switching phones on reports them", 1, phoneOn.Count(AlertKind.AccessoryBattery));

        // --- several devices at once -----------------------------------

        var two = AccessoryDriver();
        two.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15), Pad(80)));
        Eq("the flat one fires", 1, two.Count(AlertKind.AccessoryBattery));
        Check("the flat one is latched", two.IsAccessoryLatched(MouseId));
        Check("the healthy one is not", !two.IsAccessoryLatched(PadId));

        two.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15), Pad(9)));
        Eq("and then the other one fires on its own account",
            2, two.Count(AlertKind.AccessoryBattery));

        // A device with no id cannot have state kept for it, so it is passed over
        // rather than being given a shared empty-string slot that every other
        // nameless device would then share.
        var noId = AccessoryDriver();
        noId.Hold(TimeSpan.FromMinutes(5), Seen(new Accessory(string.Empty, "Nameless", AccessoryKind.Mouse, 2)));
        Eq("a device with no id fires nothing", 0, noId.Count(AlertKind.AccessoryBattery));
        Eq("and is not tracked", 0, noId.TrackedAccessories);

        // --- the rule switched off --------------------------------------

        var off = AccessoryDriver();
        off.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        Eq("armed, it fires", 1, off.Count(AlertKind.AccessoryBattery));
        off.Rules.Accessory.Enabled = false;
        off.Tick(Seen(Mouse(15)));
        Eq("switched off, it forgets every device", 0, off.TrackedAccessories);
        off.Rules.Accessory.Enabled = true;
        off.Hold(TimeSpan.FromMinutes(5), Seen(Mouse(15)));
        Eq("and switching it back on starts from a clean sheet",
            2, off.Count(AlertKind.AccessoryBattery));

        // --- the dictionary cannot grow without bound --------------------

        var crowd = AccessoryDriver();
        var many = new Accessory[AlertEngine.MaxTrackedAccessories + 20];
        for (var i = 0; i < many.Length; i++)
            many[i] = new Accessory($"dev-{i}", $"Device {i}", AccessoryKind.Headset, 90);

        crowd.Hold(TimeSpan.FromMinutes(2), Seen(many));

        // Two clauses, and the first is the one that matters. Comparing only against
        // MaxTrackedAccessories would be a check that cannot fail: raise the
        // constant and the assertion rises with it. The absolute bound is what
        // actually catches the trim being dropped.
        Check("tracking does not simply keep everything it sees",
            crowd.TrackedAccessories < many.Length,
            $"tracked {crowd.TrackedAccessories} of {many.Length}");
        Eq("and it stops at the documented cap",
            AlertEngine.MaxTrackedAccessories, crowd.TrackedAccessories);

        // --- what it says, and what it writes down -----------------------

        var said = AccessoryDriver();
        said.Hold(TimeSpan.FromMinutes(5), Seen(new Accessory("h", "Sam’s headphones", AccessoryKind.Headset, 14)));

        var alert = said.Fired.Single(a => a.Kind == AlertKind.AccessoryBattery);
        Eq("the headline names the kind", "Headset battery is low", alert.Title);
        Check("the message names the device", alert.Message.Contains("Sam’s headphones", StringComparison.Ordinal),
            alert.Message);
        Check("the message gives the reading", alert.Message.Contains("14%", StringComparison.Ordinal),
            alert.Message);

        // The privacy one. The log is a file that outlives the notification, and a
        // device name is the user's own.
        Check("there is a separate line for the log", alert.LogMessage is not null);
        Check("and it does not carry the device name",
            alert.LogMessage?.Contains("Sam’s headphones", StringComparison.Ordinal) == false,
            alert.LogMessage);
        Check("but it does carry the reading",
            alert.LogMessage?.Contains("14%", StringComparison.Ordinal) == true,
            alert.LogMessage);

        // And the line that is actually written, not just the field it comes from.
        // Without this, removing the LogMessage from AlertNotifier would put the
        // device name straight into the log and every check above would still pass.
        var line = AlertNotifier.LogLineFor(alert);
        Check("the line the log actually gets has no device name in it",
            !line.Contains("Sam’s headphones", StringComparison.Ordinal), line);
        Check("and it still says what happened",
            line.Contains("14%", StringComparison.Ordinal), line);

        // A rule with nothing to hide logs its own message, as it always has.
        var plain = new AlertEvent(AlertKind.DiskSpace, default, 2, "Disk is nearly full", "2.0 GB free.");
        Check("an ordinary alert still logs its message",
            AlertNotifier.LogLineFor(plain).Contains("2.0 GB free.", StringComparison.Ordinal));

        // An unclassified device still reads properly.
        var vague = AccessoryDriver();
        vague.Hold(TimeSpan.FromMinutes(5), Seen(new Accessory("u", "Thing", AccessoryKind.Unknown, 3)));
        Eq("an unclassified device gets a plain headline",
            "Accessory battery is low",
            vague.Fired.Single(a => a.Kind == AlertKind.AccessoryBattery).Title);
    }

    private static void Check(string name, bool condition, string? detail = null)
    {
        if (condition) { _passed++; return; }

        _failed++;
        Console.WriteLine($"  FAIL  {name}{(string.IsNullOrEmpty(detail) ? "" : "  -> " + detail)}");
    }

    private static void Eq(string name, int expected, int actual) =>
        Check(name, expected == actual, $"expected {expected} got {actual}");

    private static void Eq(string name, string expected, string actual) =>
        Check(name, string.Equals(expected, actual, StringComparison.Ordinal),
              $"expected [{expected}] got [{actual}]");

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"== {title}");
    }
}
