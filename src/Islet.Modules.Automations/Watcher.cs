// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using Islet.Core;

namespace Islet.Modules.Automations;

/// <summary>Something happened that a rule may have been waiting for.</summary>
/// <param name="Keys">Which app, monitor, device or network. Several when they came together.</param>
/// <param name="Window">The app's window, when it is about an app that has one.</param>
internal readonly record struct Event(Happening What, IReadOnlyList<string> Keys, IntPtr Window = default, Guid Rule = default)
{
    /// <summary>Whether this is what a trigger asked for. The levels, times and lengths were looked at before.</summary>
    internal bool Is(Trigger when) =>
        when.On == What && (when.Key.Length == 0 || Keys.Contains(when.Key, StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// Turns what Windows says into things that happened: compares how it is with how it was, and
/// lets what flickers settle first.
///
/// It listens only for what an armed rule needs, and the first look at anything is never
/// something that happened: switching a rule on while the laptop is unplugged is not
/// unplugging it.
/// </summary>
internal sealed class Watcher
{
    /// <summary>A loose cable makes and breaks several times a second.</summary>
    internal static readonly TimeSpan CableSettles = TimeSpan.FromSeconds(3);

    /// <summary>A dock brings its monitors one by one, and Windows takes them away and back.</summary>
    internal static readonly TimeSpan MonitorsSettle = TimeSpan.FromSeconds(3);

    /// <summary>A headset is two devices, and arrives as one and then the other.</summary>
    internal static readonly TimeSpan SoundSettles = TimeSpan.FromSeconds(2);

    internal static readonly TimeSpan WifiSettles = TimeSpan.FromSeconds(3);

    /// <summary>Some programs close the window with their picture on it before they open the real one.</summary>
    internal static readonly TimeSpan CloseSettles = TimeSpan.FromSeconds(2);

    /// <summary>Windows says it woke up twice: once by itself, and once when somebody is there.</summary>
    internal static readonly TimeSpan SameWaking = TimeSpan.FromSeconds(10);

    /// <summary>How late a time of day may be and still count. A PC that wakes at the minute is a little late.</summary>
    internal static readonly TimeSpan StillOnTime = TimeSpan.FromMinutes(5);

    /// <summary>Only while somebody is away, and only for a rule about coming back. Windows has no event for it.</summary>
    internal static readonly TimeSpan LookForSomebody = TimeSpan.FromSeconds(5);

    /// <summary>Only while nobody is touching the PC and something keeps the screen on.</summary>
    internal static readonly TimeSpan LookAtTheFilm = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How far the battery has to come back past a level before the level counts again. The
    /// reading goes to and fro by one while the charge stands still.
    /// </summary>
    internal const int BatteryMargin = 2;

    private readonly IPc _pc;
    private readonly Agenda _agenda;
    private readonly Action<Event> _tell;
    private readonly Dictionary<Guid, State> _states = [];

    private IReadOnlyList<Rule> _rules = [];
    private Source _listening;

    private PowerSource _cable = PowerSource.Unknown;
    private Dictionary<string, IntPtr> _open = [];
    private string _front = "";
    private HashSet<string> _monitors = [];
    private HashSet<string> _sound = [];
    private string _wifi = "";
    private TimeSpan? _wokeAt;

    /// <summary>What has to be remembered between one look and the next, for one rule.</summary>
    private sealed class State(Trigger when)
    {
        /// <summary>A rule that was edited begins again.</summary>
        internal Trigger When { get; } = when;

        /// <summary>The battery is on the other side of the level, so crossing it means something.</summary>
        internal bool Ready { get; set; }

        /// <summary>Nobody has been there for as long as the rule says.</summary>
        internal bool Away { get; set; }

        /// <summary>When a time of day comes next.</summary>
        internal DateTime Next { get; set; }

        /// <summary>The last date it came on, by the calendar here, so that no date has it twice.</summary>
        internal DateOnly? Last { get; set; }
    }

    internal Watcher(IPc pc, Agenda agenda, Action<Event> tell)
    {
        _pc = pc;
        _agenda = agenda;
        _tell = tell;
        _pc.Changed += OnChanged;
    }

    /// <summary>A time of day went by while the PC was asleep, or the clock jumped over it.</summary>
    internal event Action<Guid, DateTime>? Missed;

    internal Source Listening => _listening;

    /// <summary>What has to be listened to for this to be noticed.</summary>
    internal static Source Needs(Trigger when) => when.On switch
    {
        // Waking as well, because the cable can move while nobody is listening.
        Happening.Unplugged or Happening.PluggedIn => Source.Cable | Source.Wake,
        Happening.BatteryBelow or Happening.BatteryAbove => Source.Battery | Source.Wake,
        Happening.AppStarts or Happening.AppCloses or Happening.AppInFront => Source.Windows,
        Happening.TimeOfDay => Source.Clock | Source.Wake,
        Happening.Unlocked => Source.Unlock,
        Happening.Woke => Source.Wake,
        Happening.Idle or Happening.BackFromIdle => Source.Wake | Source.Unlock,
        Happening.MonitorConnected or Happening.MonitorDisconnected => Source.Monitors,
        Happening.SoundDeviceAppears or Happening.SoundDeviceGoes => Source.Sound,
        Happening.WifiJoined or Happening.WifiLeft => Source.Wifi | Source.Wake,
        _ => Source.None,
    };

    /// <summary>These rules and no others from now on.</summary>
    internal void Watch(IReadOnlyList<Rule> rules)
    {
        _rules = rules;
        var wanted = rules.Aggregate(Source.None, (all, r) => all | Needs(r.When));
        var added = wanted & ~_listening;
        _listening = wanted;
        _pc.Listen(wanted);

        // How things are now, for what was not being followed until now.
        if (added.HasFlag(Source.Cable)) _cable = _pc.Power.Source;
        if (added.HasFlag(Source.Windows))
        {
            _open = OpenNow();
            _front = _pc.Front()?.Key ?? "";
        }

        if (added.HasFlag(Source.Monitors)) _monitors = Ids(_pc.Monitors);
        if (added.HasFlag(Source.Sound)) _sound = Ids(_pc.SoundDevices);
        if (added.HasFlag(Source.Wifi)) _wifi = _pc.Wifi;

        foreach (var id in _states.Keys.Where(id => !rules.Any(r => r.Id == id && ReferenceEquals(r.When, _states[id].When))).ToArray())
            _states.Remove(id);

        foreach (var rule in rules)
        {
            if (_states.ContainsKey(rule.Id)) continue;
            var state = _states[rule.Id] = new State(rule.When);

            if (rule.When.IsBattery) state.Ready = IsReady(rule.When, _pc.Power.PercentRemaining);
            else if (rule.When.IsIdle) state.Away = Idle >= Limit(rule.When);
            else if (rule.When.On == Happening.TimeOfDay) state.Next = NextTime(rule.When, _pc.UtcNow, _pc.Zone, null);
        }

        // Whatever was waiting for something that no rule asks about any more.
        if (!wanted.HasFlag(Source.Cable)) _agenda.Drop(Source.Cable);
        if (!wanted.HasFlag(Source.Monitors)) _agenda.Drop(Source.Monitors);
        if (!wanted.HasFlag(Source.Sound)) _agenda.Drop(Source.Sound);
        if (!wanted.HasFlag(Source.Wifi)) _agenda.Drop(Source.Wifi);
        if (!wanted.HasFlag(Source.Windows)) _agenda.Drop(Source.Windows);

        ArmIdle();
        ArmTimes();
    }

    internal void Stop()
    {
        _pc.Changed -= OnChanged;
        _pc.Listen(Source.None);
        _listening = Source.None;
        _rules = [];
        _states.Clear();
    }

    private void OnChanged(Source what)
    {
        // Something that was on its way when the last rule about it was switched off.
        if ((what & _listening) == 0) return;

        switch (what)
        {
            case Source.Cable: Settle(Source.Cable, CableSettles, LookAtCable); break;
            case Source.Battery: LookAtBattery(); break;
            case Source.Windows: LookAtWindows(); break;
            case Source.Monitors: Settle(Source.Monitors, MonitorsSettle, LookAtMonitors); break;
            case Source.Sound: Settle(Source.Sound, SoundSettles, LookAtSound); break;
            case Source.Wifi: Settle(Source.Wifi, WifiSettles, LookAtWifi); break;
            case Source.Clock: OnClock(); break;
            case Source.Unlock:
                LookForPeople();
                Tell(Happening.Unlocked);
                break;
            case Source.Wake: OnWake(); break;
        }
    }

    /// <summary>Begins to wait again each time, so that it is looked at once it has stopped changing.</summary>
    private void Settle(Source what, TimeSpan time, Action look) => _agenda.Set(what, time, look);

    private void Tell(Happening what, IReadOnlyList<string>? keys = null, IntPtr window = default) =>
        _tell(new Event(what, keys ?? [], window));

    /// <summary>For the kinds where each rule has a level, a length or a time of its own.</summary>
    private void TellOne(Rule rule) => _tell(new Event(rule.When.On, [], Rule: rule.Id));

    private void OnWake()
    {
        var again = _wokeAt is { } before && _pc.Elapsed - before < SameWaking;
        _wokeAt = _pc.Elapsed;

        if (_listening.HasFlag(Source.Cable)) Settle(Source.Cable, CableSettles, LookAtCable);
        if (_listening.HasFlag(Source.Wifi)) Settle(Source.Wifi, WifiSettles, LookAtWifi);
        if (_listening.HasFlag(Source.Battery)) LookAtBattery();
        LookForPeople();
        LookAtTimes();
        if (!again) Tell(Happening.Woke);
    }

    // ---- power ----

    private void LookAtCable()
    {
        var now = _pc.Power.Source;

        // Not knowing is not a change, in either direction.
        if (now == PowerSource.Unknown || now == _cable) return;

        var first = _cable == PowerSource.Unknown;
        _cable = now;
        if (!first) Tell(now == PowerSource.Battery ? Happening.Unplugged : Happening.PluggedIn);
    }

    private void LookAtBattery()
    {
        var power = _pc.Power;
        if (!power.HasBattery) return;

        foreach (var (rule, state) in Mine(w => w.IsBattery))
        {
            var beyond = rule.When.On == Happening.BatteryBelow
                ? power.PercentRemaining < rule.When.Number
                : power.PercentRemaining > rule.When.Number;

            if (beyond && state.Ready)
            {
                state.Ready = false;
                TellOne(rule);
            }
            else if (!beyond && !state.Ready)
            {
                state.Ready = rule.When.On == Happening.BatteryBelow
                    ? power.PercentRemaining >= Math.Min(100, rule.When.Number + BatteryMargin)
                    : power.PercentRemaining <= Math.Max(0, rule.When.Number - BatteryMargin);
            }
        }
    }

    private static bool IsReady(Trigger when, int percent) =>
        when.On == Happening.BatteryBelow ? percent >= when.Number : percent <= when.Number;

    // ---- apps ----

    private Dictionary<string, IntPtr> OpenNow()
    {
        var open = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
        foreach (var app in _pc.OpenApps()) open.TryAdd(app.Key, app.Window);
        return open;
    }

    /// <summary>Goes by windows. A program without one is never noticed, and one that goes to the tray has closed.</summary>
    private void LookAtWindows()
    {
        var now = OpenNow();
        var started = now.Where(a => !_open.ContainsKey(a.Key)).ToArray();

        // A closed one stays in the list until it has been gone for a moment.
        var gone = _open.Where(a => !now.ContainsKey(a.Key)).ToArray();
        _open = now;
        foreach (var (key, _) in gone) _open[key] = IntPtr.Zero;

        // Only for one that went just now, or a busy desktop would put this off for ever.
        if (gone.Any(a => a.Value != IntPtr.Zero)) Settle(Source.Windows, CloseSettles, LookAtClosed);

        foreach (var (key, window) in started) Tell(Happening.AppStarts, [key], window);

        // Null is the Start menu and the like, over an app that is still the one in use.
        if (_pc.Front() is not { } front || front.Key == _front) return;
        _front = front.Key;
        if (front.Key.Length > 0) Tell(Happening.AppInFront, [front.Key], front.Window);
    }

    private void LookAtClosed()
    {
        var now = OpenNow();
        var closed = _open.Keys.Where(k => !now.ContainsKey(k)).ToArray();
        foreach (var key in closed) _open.Remove(key);

        // One at a time: each is a program of its own, and a rule names one.
        foreach (var key in closed) Tell(Happening.AppCloses, [key]);
    }

    // ---- what is plugged in, and the network ----

    private void LookAtMonitors() =>
        Compare(ref _monitors, Ids(_pc.Monitors), Happening.MonitorConnected, Happening.MonitorDisconnected);

    private void LookAtSound() =>
        Compare(ref _sound, Ids(_pc.SoundDevices), Happening.SoundDeviceAppears, Happening.SoundDeviceGoes);

    private void Compare(ref HashSet<string> before, HashSet<string> now, Happening came, Happening went)
    {
        var added = now.Except(before).ToArray();
        var removed = before.Except(now).ToArray();
        before = now;
        if (removed.Length > 0) Tell(went, removed);
        if (added.Length > 0) Tell(came, added);
    }

    private static HashSet<string> Ids(IReadOnlyList<Thing> things) =>
        things.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void LookAtWifi()
    {
        var before = _wifi;
        _wifi = _pc.Wifi;
        if (string.Equals(before, _wifi, StringComparison.OrdinalIgnoreCase)) return;
        if (before.Length > 0) Tell(Happening.WifiLeft, [before]);
        if (_wifi.Length > 0) Tell(Happening.WifiJoined, [_wifi]);
    }

    // ---- nobody there ----

    private static TimeSpan Limit(Trigger when) => TimeSpan.FromMinutes(when.Number);

    /// <summary>Opening the lid is somebody being there, and Windows counts it as nothing being touched.</summary>
    private TimeSpan Idle =>
        _wokeAt is { } woke && _pc.Elapsed - woke < _pc.Idle ? _pc.Elapsed - woke : _pc.Idle;

    private void LookForPeople()
    {
        foreach (var (rule, state) in Mine(w => w.IsIdle))
        {
            var idle = Idle >= Limit(rule.When);
            if (idle == state.Away) continue;

            // Watching a film, or on a call.
            if (idle && _pc.IsScreenHeldOn) continue;

            state.Away = idle;
            if (idle == (rule.When.On == Happening.Idle)) TellOne(rule);
        }

        ArmIdle();
    }

    /// <summary>
    /// Windows has no event for nobody being there. But the soonest it can be true is known, so
    /// this waits for that moment, and most of the time finds that somebody was there meanwhile.
    /// </summary>
    private void ArmIdle()
    {
        TimeSpan? soonest = null;
        foreach (var (rule, state) in Mine(w => w.IsIdle))
        {
            var limit = Limit(rule.When);
            var left = limit - Idle;
            var wait = !state.Away
                ? left > TimeSpan.Zero ? left : LookAtTheFilm

                // For a rule about being away, coming back matters only because it has to be
                // away for the whole length again, so there is no hurry to notice.
                : rule.When.On == Happening.BackFromIdle ? LookForSomebody : limit;
            if (soonest is null || wait < soonest) soonest = wait;
        }

        if (soonest is { } time) _agenda.Set(Happening.Idle, time, LookForPeople);
        else _agenda.Drop(Happening.Idle);
    }

    // ---- times of day ----

    /// <summary>
    /// The next time it is this time on the clock on the wall, on one of the chosen days. One
    /// that does not exist on the night the clocks go forward comes when it would have, and one
    /// that happens twice when they go back comes the first time.
    /// </summary>
    internal static DateTime NextTime(Trigger when, DateTime utc, TimeZoneInfo zone, DateOnly? last)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));

        // From yesterday, because a time moved by the clocks going forward can be after midnight.
        for (var day = -1; day <= 15; day++)
        {
            var date = today.AddDays(day);
            if (date == last || (when.Days.Count > 0 && !when.Days.Contains(date.DayOfWeek))) continue;

            var at = date.ToDateTime(when.At);
            DateTime moment;
            if (zone.IsInvalidTime(at)) moment = at - zone.GetUtcOffset(at.AddHours(-3));
            else if (zone.IsAmbiguousTime(at)) moment = at - zone.GetAmbiguousTimeOffsets(at).Max();
            else moment = at - zone.GetUtcOffset(at);

            moment = DateTime.SpecifyKind(moment, DateTimeKind.Utc);
            if (moment > utc) return moment;
        }

        return DateTime.MaxValue;
    }

    private void OnClock()
    {
        LookAtTimes();

        // The clock may have gone back, or the PC to another country.
        foreach (var (rule, state) in Mine(w => w.On == Happening.TimeOfDay))
            state.Next = NextTime(rule.When, _pc.UtcNow, _pc.Zone, state.Last);
        ArmTimes();
    }

    private void LookAtTimes()
    {
        var now = _pc.UtcNow;
        foreach (var (rule, state) in Mine(w => w.On == Happening.TimeOfDay))
        {
            if (now < state.Next) continue;

            var due = state.Next;
            state.Last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(due, _pc.Zone));
            state.Next = NextTime(rule.When, now, _pc.Zone, state.Last);

            if (now - due <= StillOnTime) TellOne(rule);
            else Missed?.Invoke(rule.Id, due);
        }

        ArmTimes();
    }

    private void ArmTimes()
    {
        var next = Mine(w => w.On == Happening.TimeOfDay).Select(m => m.State.Next).DefaultIfEmpty(DateTime.MaxValue).Min();
        if (next == DateTime.MaxValue) _agenda.Drop(Happening.TimeOfDay);
        else _agenda.Set(Happening.TimeOfDay, next - _pc.UtcNow, LookAtTimes);
    }

    /// <summary>In a list, because telling somebody can end with other rules than these.</summary>
    private List<(Rule Rule, State State)> Mine(Func<Trigger, bool> kind) =>
        [.. _rules.Where(r => kind(r.When) && _states.ContainsKey(r.Id)).Select(r => (r, _states[r.Id]))];
}
