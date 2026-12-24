// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Islet.Core;

namespace Islet.Modules.Power.Tests;

/// <summary>Thrown by the pretend computer at the moment it is told to die.</summary>
internal sealed class KilledException : Exception;

/// <summary>
/// A laptop that behaves as the real one was measured to: each plan holds a brightness for
/// mains and one for battery, the screen takes the one that applies when a plan is selected
/// or the cable moves, and the brightness slider writes both.
///
/// Game mode is in here as well, doing what GameMode.cs does: remember the plan in force,
/// select High performance, and put back what it remembered without looking.
/// </summary>
internal sealed class FakeLaptop : IPowerPlans, ICable
{
    internal static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    internal static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    internal static readonly Guid High = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    internal sealed class Stored(string name, int mains, int battery)
    {
        public string Name { get; } = name;
        public int Mains { get; set; } = mains;
        public int Battery { get; set; } = battery;
    }

    internal Dictionary<Guid, Stored> Plans { get; } = new()
    {
        [Balanced] = new("Balanced", 100, 80),
        [Saver] = new("Power saver", 90, 70),
        [High] = new("High performance", 95, 95),
    };

    internal Guid InForce { get; private set; } = Balanced;

    internal PowerSource Source { get; private set; } = PowerSource.Mains;

    internal int Screen { get; private set; } = 100;

    /// <summary>Every brightness the screen has shown, so that a flash can be seen.</summary>
    internal List<int> Shown { get; } = [];

    /// <summary>Changes left before this process is killed. Null for never.</summary>
    internal int? DiesAfter { get; set; }

    internal bool RefusesBrightness { get; set; }

    /// <summary>How many brightness changes are refused before the rest are taken.</summary>
    internal int RefusesNext { get; set; }

    internal bool RefusesPlans { get; set; }

    internal int Changes { get; private set; }

    /// <summary>Everything that has to be the same again afterwards.</summary>
    internal string State => $"{Plans[InForce].Name}; " +
        string.Join(", ", Plans.Values.Select(p => $"{p.Name} {p.Mains}/{p.Battery}"));

    private void Change()
    {
        if (DiesAfter is { } left)
        {
            if (left == 0) throw new KilledException();
            DiesAfter = left - 1;
        }

        Changes++;
    }

    private void Light()
    {
        var plan = Plans[InForce];
        Screen = Source == PowerSource.Battery ? plan.Battery : plan.Mains;
        Shown.Add(Screen);
    }

    private void Select(Guid plan)
    {
        InForce = plan;
        Light();
    }

    // ---- what a person does ----

    internal void Slide(int percent)
    {
        Plans[InForce].Mains = Plans[InForce].Battery = percent;
        Light();
    }

    internal void PickPlan(Guid plan) => Select(plan);

    internal void Unplug() => MoveCable(PowerSource.Battery);

    internal void PlugIn() => MoveCable(PowerSource.Mains);

    internal void MoveCable(PowerSource source)
    {
        Source = source;
        Light();
        Changed?.Invoke();
    }

    /// <summary>Windows calling about something else, such as a percent of charge.</summary>
    internal void Mention() => Changed?.Invoke();

    // ---- game mode ----

    internal bool GameOn { get; private set; }

    /// <summary>What game mode remembers, which is also what is in its note on disk.</summary>
    private Guid? _remembered;

    internal void StartGame(bool highAllowed = true)
    {
        _remembered = InForce;
        if (highAllowed) Select(High);
        GameOn = true;
    }

    internal void EndGame()
    {
        if (!GameOn) return;
        Select(_remembered!.Value);
        _remembered = null;
        GameOn = false;
    }

    // ---- IPowerPlans ----

    Guid? IPowerPlans.Active => InForce;

    public Guid? Underneath => GameOn ? _remembered : InForce;

    public bool SetUnderneath(Guid plan)
    {
        if (RefusesPlans) return false;
        Change();

        if (!GameOn)
        {
            Select(plan);
            return true;
        }

        if (_remembered != High && InForce == _remembered) Select(plan);
        _remembered = plan;
        return true;
    }

    public bool Exists(Guid plan) => Plans.ContainsKey(plan);

    public string NameOf(Guid plan) => Plans[plan].Name;

    /// <summary>Windows leaves High performance out of the list on most laptops.</summary>
    public IReadOnlyList<PowerPlan> All() =>
        [.. Plans.Where(p => p.Key != High).Select(p => new PowerPlan(p.Key, p.Value.Name))];

    public (int? ScreenOff, int? Sleep) IdleOnBattery(Guid plan) => plan == Saver ? (180, 0) : (null, null);

    public int? ReadBrightness(Guid plan, bool onMains) =>
        Plans.TryGetValue(plan, out var stored) ? (onMains ? stored.Mains : stored.Battery) : null;

    public bool WriteBrightness(Guid plan, bool onMains, int percent)
    {
        if (RefusesBrightness || RefusesNext-- > 0) return false;
        Change();

        if (onMains) Plans[plan].Mains = percent;
        else Plans[plan].Battery = percent;
        return true;
    }

    public void Refresh()
    {
        Change();
        Light();
    }

    // ---- ICable ----

    internal bool HasBatteryNow { get; set; } = true;

    internal bool Listening { get; private set; }

    public bool HasBattery => HasBatteryNow;

    public PowerSource Read() => Source;

    public event Action? Changed;

    public void Listen() => Listening = true;

    public void Dispose() => Listening = false;
}

/// <summary>Waits only as long as it is told to.</summary>
internal sealed class FakeDelay : IDelay
{
    private Action? _then;

    internal int Started { get; private set; }

    internal bool Waiting => _then is not null;

    public void Start(TimeSpan wait, Action then)
    {
        Started++;
        _then = then;
    }

    public void Cancel() => _then = null;

    internal void Pass()
    {
        var then = _then;
        _then = null;
        then?.Invoke();
    }
}

internal sealed class FakePauser : IModulePauser
{
    internal HashSet<string> Running { get; } = new(StringComparer.Ordinal) { "clipboard", "watch" };

    internal List<string> Log { get; } = [];

    public IReadOnlyList<PausableModule> Candidates() =>
        [new("clipboard", "Clipboard", true), new("watch", "Watched windows", true), new("mixer", "Mixer", false)];

    public bool Pause(string id)
    {
        if (!Running.Remove(id)) return false;
        Log.Add("-" + id);
        return true;
    }

    public void Resume(string id)
    {
        Running.Add(id);
        Log.Add("+" + id);
    }
}

internal sealed class FakeTheme : IWindowsTheme
{
    internal List<bool> Sets { get; } = [];

    internal bool Dark { get; set; }

    public bool LightSwitchIsRunning { get; set; }

    public void Set(bool dark)
    {
        Dark = dark;
        Sets.Add(dark);
    }
}

/// <summary>A clock and the alarm on it. Going forward rings the alarm; jumping does not.</summary>
internal sealed class FakeClock(DateTime utc, TimeZoneInfo zone) : IWallClock, IAlarm
{
    public DateTime UtcNow { get; private set; } = utc;

    public TimeZoneInfo Zone { get; set; } = zone;

    internal DateTime? Due { get; private set; }

    /// <summary>How often anything was woken.</summary>
    internal int Rings { get; private set; }

    internal bool Closed { get; private set; }

    public event Action? Jumped;

    public event Action? Rang;

    public void Listen() => Closed = false;

    public void Set(DateTime utc) => Due = utc;

    public void Clear() => Due = null;

    public void Dispose() => Closed = true;

    internal DateTime Local => TimeZoneInfo.ConvertTimeFromUtc(UtcNow, Zone);

    /// <summary>Lets time pass, awake.</summary>
    internal void Pass(TimeSpan time)
    {
        var until = UtcNow + time;
        while (Due is { } due && due <= until)
        {
            UtcNow = due;
            Due = null;
            Rings++;
            if (Rings > 10_000) throw new InvalidOperationException("the alarm never stops");
            Rang?.Invoke();
        }

        UtcNow = until;
    }

    /// <summary>Time passes with nothing running, and then the computer says it is awake.</summary>
    internal void Sleep(TimeSpan time)
    {
        UtcNow += time;
        Jumped?.Invoke();
    }

    internal void SetClock(DateTime utc)
    {
        UtcNow = utc;
        Jumped?.Invoke();
    }

    internal void Fly(TimeZoneInfo to)
    {
        Zone = to;
        Jumped?.Invoke();
    }
}

internal sealed class FakeModule(string id, string name, bool available = true) : IModule
{
    internal int Starts { get; private set; }

    public string Id => id;

    public string Name => name;

    public string Description => name;

    public bool IsAvailable => available;

    public string? UnavailableReason => available ? null : "no";

    public bool EnabledByDefault => true;

    public void Start() => Starts++;

    public void Stop()
    {
    }
}

/// <summary>A note file of its own for each check.</summary>
internal static class Notes
{
    private static int _next;

    internal static string New() => Path.Combine(Log.Directory, "checks", $"note-{System.Threading.Interlocked.Increment(ref _next)}.json");
}
